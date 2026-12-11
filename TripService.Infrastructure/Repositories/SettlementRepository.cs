using System.Data;
using Microsoft.EntityFrameworkCore;
using TripService.Application.Expenses;
using TripService.Application.Trips;
using TripService.Domain.Entities;
using TripService.Infrastructure.Persistence;

namespace TripService.Infrastructure.Repositories;

public sealed class SettlementRepository(
    AppDbContext context,
    ITripRepository trips,
    IExpenseRepository expenses) : ISettlementRepository
{
    public async Task<SettlementResult> SettleAsync(
        int userId,
        int tripId,
        SettleDebtCommand command,
        string idempotencyKey,
        CancellationToken ct)
    {
        Validate(command, idempotencyKey);

        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct)
            : null;

        await TripFinanceLock.AcquireAsync(context, tripId, ct);

        var actor = await trips.GetAccessAsync(userId, tripId, ct);
        if (actor is null)
            return new SettlementResult(SettlementStatus.NotFound);

        var previous = await context.Logs
            .AsNoTracking()
            .Where(log => log.TripId == tripId && log.UserId == userId &&
                log.ActionType == "DebtSettled" && log.IdempotencyKey == idempotencyKey)
            .Select(log => new { log.FromMemberId, log.ToMemberId, log.Amount })
            .SingleOrDefaultAsync(ct);

        if (previous is not null)
        {
            var sameCommand = previous.FromMemberId == command.FromMemberId &&
                previous.ToMemberId == command.ToMemberId && previous.Amount == command.Amount;
            return new SettlementResult(sameCommand ? SettlementStatus.Confirmed : SettlementStatus.Conflict);
        }

        var members = await context.TripMembers
            .AsNoTracking()
            .Where(member => member.TripId == tripId && member.Status == "Accepted" &&
                (member.Id == command.FromMemberId || member.Id == command.ToMemberId))
            .Select(member => new { member.Id, member.UserId })
            .ToListAsync(ct);

        if (members.Count != 2)
            return new SettlementResult(SettlementStatus.NotFound);

        var debtor = members.Single(member => member.Id == command.FromMemberId);
        var canConfirm = debtor.UserId is int debtorUserId
            ? debtorUserId == userId
            : actor.Role == "Owner";
        if (!canConfirm)
            return new SettlementResult(SettlementStatus.Forbidden);

        var source = await expenses.GetBalanceSourceAsync(tripId, ct);
        var matchesCurrentTransfer = TripBalanceCalculator.Calculate(source).Any(transfer =>
            transfer.FromMemberId == command.FromMemberId && transfer.ToMemberId == command.ToMemberId &&
            transfer.Amount == command.Amount);

        if (!matchesCurrentTransfer)
            return new SettlementResult(SettlementStatus.Conflict);

        var log = new Log
        {
            UserId = userId,
            TripId = tripId,
            ActionType = "DebtSettled",
            ActionMessage = "Подтверждение погашения долга",
            FromMemberId = command.FromMemberId,
            ToMemberId = command.ToMemberId,
            Amount = command.Amount,
            IdempotencyKey = idempotencyKey,
            Timestamp = DateTime.UtcNow
        };

        context.Logs.Add(log);
        try
        {
            await context.SaveChangesAsync(ct);
        }
        catch
        {
            context.Entry(log).State = EntityState.Detached;
            throw;
        }

        if (transaction is not null)
            await transaction.CommitAsync(ct);

        return new SettlementResult(SettlementStatus.Confirmed);
    }

    private static void Validate(SettleDebtCommand command, string idempotencyKey)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (command.FromMemberId <= 0 || command.ToMemberId <= 0 ||
            command.FromMemberId == command.ToMemberId || command.Amount <= 0 ||
            command.Amount > ExpenseSplitCalculator.MaxAmount || decimal.Round(command.Amount, 2) != command.Amount)
        {
            throw new ArgumentException("Некорректные данные погашения.", nameof(command));
        }

        if (string.IsNullOrEmpty(idempotencyKey) || idempotencyKey.Length > 128 ||
            idempotencyKey.Any(character => character < '!' || character > '~' || character == ','))
        {
            throw new ArgumentException("Некорректный ключ идемпотентности.", nameof(idempotencyKey));
        }
    }
}
