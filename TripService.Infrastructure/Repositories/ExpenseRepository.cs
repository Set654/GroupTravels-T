using TripService.Application.Expenses;
using TripService.Application.Receipts;
using TripService.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using TripService.Domain.Entities;
using System.Data;

namespace TripService.Infrastructure.Repositories;

public class ExpenseRepository : IExpenseRepository
{
    private readonly AppDbContext _context;

    public ExpenseRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<int> CreateAsync(
    int userId,
    int tripId,
    int payerMemberId,
    string title,
    string category,
    decimal totalAmount,
    IReadOnlyList<ExpenseShare> splits,
    CancellationToken ct,
    byte[]? receiptThumbnail = null)
    {
        if (receiptThumbnail is not null &&
            (receiptThumbnail.Length is < 3 or > ReceiptThumbnailLimits.MaxThumbnailBytes ||
             receiptThumbnail[0] != 255 ||
             receiptThumbnail[1] != 216 || receiptThumbnail[2] != 255))
            throw new ArgumentException("Некорректная миниатюра чека.", nameof(receiptThumbnail));

        const decimal maxAmount = 9999999999999999.99m;

        if (totalAmount <= 0 ||
            totalAmount > maxAmount ||
            decimal.Round(totalAmount, 2) != totalAmount)
        {
            throw new ArgumentException(
                "Некорректная сумма расхода.",
                nameof(totalAmount));
        }

        if (string.IsNullOrWhiteSpace(title) || title.Length > 500)
            throw new ArgumentException(
                "Некорректное название расхода.", nameof(title));

        if (string.IsNullOrWhiteSpace(category) || category.Length > 100)
            throw new ArgumentException(
                "Некорректная категория расхода.", nameof(category));

        if (splits == null || splits.Count == 0)
        {
            throw new ArgumentException(
                "Необходимо указать хотя бы одну долю.",
                nameof(splits));
        }

        var shares = splits.ToArray();

        decimal sum = 0;

        foreach (var split in shares)
        {
            if (split == null ||
                split.ShareAmount < 0 ||
                split.ShareAmount > totalAmount ||
                decimal.Round(split.ShareAmount, 2) != split.ShareAmount)
            {
                throw new ArgumentException(
                    "Некорректная сумма доли.",
                    nameof(splits));
            }

            sum += split.ShareAmount;

            if (sum > totalAmount)
                throw new ArgumentException(
                    "Сумма долей превышает сумму расхода.",
                    nameof(splits));
        }

        if (sum != totalAmount)
        {
            throw new ArgumentException(
                "Сумма долей не совпадает с общей суммой расхода.",
                nameof(splits));
        }

        var memberIds = shares
            .Select(s => s.MemberId)
            .ToList();

        if (memberIds.Distinct().Count() != memberIds.Count)
        {
            throw new ArgumentException(
                "Участники расхода не должны повторяться.",
                nameof(splits));
        }

        var requiredMemberIds = memberIds
            .Append(payerMemberId)
            .Distinct()
            .ToList();

        await using var transaction =
            _context.Database.CurrentTransaction == null
                ? await _context.Database.BeginTransactionAsync(
                    IsolationLevel.ReadCommitted, ct)
                : null;

        await TripFinanceLock.AcquireAsync(
            _context,
            tripId,
            ct);
        var validMemberIds = await _context.TripMembers
            .AsNoTracking()
            .Where(m =>
                m.TripId == tripId &&
                m.Status == "Accepted" &&
                requiredMemberIds.Contains(m.Id))
            .Select(m => m.Id)
            .ToListAsync(ct);

        if (validMemberIds.Count != requiredMemberIds.Count)
        {
            throw new ArgumentException(
                "Плательщик и участники расхода должны быть " +
                "принятыми участниками данной поездки.");
        }

        var initiatorExists = await _context.TripMembers
    .AsNoTracking()
    .AnyAsync(m =>
        m.TripId == tripId &&
        m.UserId == userId &&
        m.Status == "Accepted",
        ct);

        if (!initiatorExists)
        {
            throw new UnauthorizedAccessException(
                "Пользователь не является принятым участником поездки.");
        }

        var expense = new Expense
        {
            TripId = tripId,
            PaidMemberId = payerMemberId,
            Title = title,
            Category = category,
            Amount = totalAmount,
            ReceiptPhotoUrl = null,
            ReceiptThumbnail = receiptThumbnail,
            CreatedAt = DateTime.UtcNow
        };

        var expenseSplits = shares
            .Select(s => new ExpenseSplit
            {
                Expense = expense,
                MemberId = s.MemberId,
                ShareAmount = s.ShareAmount
            })
            .ToList();

        var log = new Log
        {
            UserId = userId,
            TripId = tripId,
            ActionType = "ExpenseCreated",
            ActionMessage = $"Добавление расхода «{title}»",
            Amount = totalAmount,
            Timestamp = DateTime.UtcNow,
            FromMemberId = null,
            ToMemberId = null
        };

        _context.Expenses.Add(expense);
        _context.ExpenseSplits.AddRange(expenseSplits);
        _context.Logs.Add(log);

        await _context.SaveChangesAsync(ct);

        if (transaction != null)
        {
            await transaction.CommitAsync(ct);
        }

        return expense.Id;
    }

    public async Task<IReadOnlyList<ExpenseItem>> ListAsync(
    int tripId,
    CancellationToken ct)
    {
        var expenses = await _context.Expenses
            .AsNoTracking()
            .Where(e => e.TripId == tripId)
            .OrderByDescending(e => e.CreatedAt)
            .ThenByDescending(e => e.Id)
            .Select(e => new ExpenseItem(
                e.Id,
                e.TripId,
                e.PaidMemberId,
                e.Title,
                e.Category,
                e.Amount,
                e.CreatedAt,
                _context.ExpenseSplits
                    .Where(s => s.ExpenseId == e.Id)
                    .OrderBy(s => s.MemberId)
                    .Select(s => new ExpenseShare(
                        s.MemberId,
                        s.ShareAmount
                    ))
                    .ToList(),
                e.ReceiptThumbnail != null
            ))
            .ToListAsync(ct);

        return expenses;
    }

    public Task<byte[]?> GetReceiptThumbnailAsync(int userId, int tripId, int expenseId, CancellationToken ct) =>
        _context.Expenses.AsNoTracking()
            .Where(e => e.Id == expenseId && e.TripId == tripId &&
                _context.TripMembers.Any(m => m.TripId == tripId && m.UserId == userId &&
                    m.Status == "Accepted"))
            .Select(e => e.ReceiptThumbnail)
            .SingleOrDefaultAsync(ct);

    public async Task<BalanceSource> GetBalanceSourceAsync(
        int tripId,
        CancellationToken ct)
    {
        // Settlement callers hold the trip finance lock in their existing transaction.
        await using var transaction = _context.Database.CurrentTransaction is null
            ? await _context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct)
            : null;

        var members = await _context.TripMembers
            .AsNoTracking()
            .Where(m => m.TripId == tripId && m.Status == "Accepted")
            .OrderBy(m => m.Id)
            .Select(m => new MemberSnapshot(
                m.Id,
                m.UserId == null
                    ? m.VirtualName!
                    : m.User!.Name,
                m.UserId == null
                    ? null
                    : m.User!.TbankPaymentUrl
            ))
            .ToListAsync(ct);

        var expenseItems = await ListAsync(tripId, ct);

        var expenses = expenseItems
            .Select(e => new ExpenseSnapshot(
                e.PaidByMemberId,
                e.TotalAmount,
                e.Splits
            ))
            .ToList();

        var logs = await _context.Logs
            .AsNoTracking()
            .Where(l =>
                l.TripId == tripId &&
                l.ActionType == "DebtSettled")
            .OrderBy(l => l.Id)
            .Select(l => new
            {
                l.FromMemberId,
                l.ToMemberId,
                l.Amount
            })
            .ToListAsync(ct);

        var memberIds = members
            .Select(m => m.MemberId)
            .ToHashSet();

        if (expenses.Any(expense => !memberIds.Contains(expense.PaidByMemberId) ||
            expense.Splits.Any(split => !memberIds.Contains(split.MemberId))))
        {
            throw new InvalidOperationException(
                "Расход ссылается на участника вне финансового снимка поездки.");
        }

        var settlements = new List<SettlementRecord>();

        foreach (var log in logs)
        {
            if (log.FromMemberId is not int from ||
                log.ToMemberId is not int to ||
                log.Amount is not decimal amount ||
                amount <= 0 ||
                from == to ||
                !memberIds.Contains(from) ||
                !memberIds.Contains(to))
            {
                throw new InvalidOperationException(
                    "Обнаружена некорректная запись о погашении долга.");
            }

            settlements.Add(new SettlementRecord(
                from,
                to,
                amount
            ));
        }

        if (transaction is not null)
            await transaction.CommitAsync(ct);

        return new BalanceSource(
            members,
            expenses,
            settlements
        );
    }
}