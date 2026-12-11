using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TripService.Application.Expenses;
using TripService.Domain.Entities;
using TripService.Infrastructure.Persistence;
using TripService.Infrastructure.Repositories;

namespace TripService.Infrastructure.Tests.Repositories;

public class SettlementRepositoryTests
{
    [Fact]
    public async Task SettleAsync_WhenDebtorConfirmsFullTransfer_ReplaysOnlyIdenticalCommand()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var trip = await SeedTripAsync(context);
        var repository = CreateRepository(context);
        var key = new string('K', 128);

        var confirmed = await repository.SettleAsync(trip.DebtorUserId!.Value, trip.Id, trip.Debt, key, CancellationToken.None);
        var replay = await repository.SettleAsync(trip.DebtorUserId.Value, trip.Id, trip.Debt, key, CancellationToken.None);
        var changed = await repository.SettleAsync(
            trip.DebtorUserId.Value, trip.Id, trip.Debt with { Amount = 499m }, key, CancellationToken.None);
        var newKey = await repository.SettleAsync(trip.DebtorUserId.Value, trip.Id, trip.Debt, "new-key", CancellationToken.None);

        Assert.Equal(SettlementStatus.Confirmed, confirmed.Status);
        Assert.Equal(SettlementStatus.Confirmed, replay.Status);
        Assert.Equal(SettlementStatus.Conflict, changed.Status);
        Assert.Equal(SettlementStatus.Conflict, newKey.Status);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        var log = await DebtLogs(context, trip.Id).SingleAsync();
        Assert.Equal(trip.DebtorUserId, log.UserId);
        Assert.Equal(trip.Debt.FromMemberId, log.FromMemberId);
        Assert.Equal(trip.Debt.ToMemberId, log.ToMemberId);
        Assert.Equal(trip.Debt.Amount, log.Amount);
        Assert.Equal(key, log.IdempotencyKey);
        Assert.Equal(DateTimeKind.Utc, log.Timestamp.Kind);
        Assert.DoesNotContain(key, log.ActionMessage);

        var source = await new ExpenseRepository(context).GetBalanceSourceAsync(trip.Id, CancellationToken.None);
        Assert.Single(source.Expenses);
        Assert.Empty(TripBalanceCalculator.Calculate(source));
    }

    [Fact]
    public async Task SettleAsync_WhenOwnerIsRealDebtorsCreditor_ReturnsForbidden()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var trip = await SeedTripAsync(context);
        var repository = CreateRepository(context);

        var result = await repository.SettleAsync(trip.OwnerUserId, trip.Id, trip.Debt, "key", CancellationToken.None);

        Assert.Equal(SettlementStatus.Forbidden, result.Status);
        Assert.False(await DebtLogs(context, trip.Id).AnyAsync());
    }

    [Fact]
    public async Task SettleAsync_WhenDebtorIsVirtual_OnlyOwnerCanConfirm()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var trip = await SeedTripAsync(context, virtualDebtor: true);
        var member = new TripMember
        {
            TripId = trip.Id,
            User = CreateUser("Участник без права подтверждения"),
            Role = "Member",
            Status = "Accepted"
        };
        context.TripMembers.Add(member);
        await context.SaveChangesAsync();
        var repository = CreateRepository(context);

        var forbidden = await repository.SettleAsync(member.UserId!.Value, trip.Id, trip.Debt, "key", CancellationToken.None);
        var confirmed = await repository.SettleAsync(trip.OwnerUserId, trip.Id, trip.Debt, "key", CancellationToken.None);

        Assert.Equal(SettlementStatus.Forbidden, forbidden.Status);
        Assert.Equal(SettlementStatus.Confirmed, confirmed.Status);
        Assert.Equal(trip.OwnerUserId, (await DebtLogs(context, trip.Id).SingleAsync()).UserId);
    }

    [Fact]
    public async Task SettleAsync_WhenActorOrDebtParticipantLacksAccess_ReturnsNotFound()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var trip = await SeedTripAsync(context);
        var otherTrip = await SeedTripAsync(context);
        var pending = new TripMember
        {
            TripId = trip.Id,
            User = CreateUser("Приглашённый участник"),
            Role = "Member",
            Status = "Pending"
        };
        context.TripMembers.Add(pending);
        await context.SaveChangesAsync();
        var repository = CreateRepository(context);

        var outsider = await repository.SettleAsync(otherTrip.OwnerUserId, trip.Id, trip.Debt, "key", CancellationToken.None);
        var pendingActor = await repository.SettleAsync(pending.UserId!.Value, trip.Id, trip.Debt, "key", CancellationToken.None);
        var pendingCreditor = await repository.SettleAsync(trip.DebtorUserId!.Value, trip.Id,
            trip.Debt with { ToMemberId = pending.Id }, "key", CancellationToken.None);
        var outsiderCreditor = await repository.SettleAsync(trip.DebtorUserId.Value, trip.Id,
            trip.Debt with { ToMemberId = otherTrip.Debt.ToMemberId }, "key", CancellationToken.None);

        Assert.Equal(SettlementStatus.NotFound, outsider.Status);
        Assert.Equal(SettlementStatus.NotFound, pendingActor.Status);
        Assert.Equal(SettlementStatus.NotFound, pendingCreditor.Status);
        Assert.Equal(SettlementStatus.NotFound, outsiderCreditor.Status);
        Assert.False(await DebtLogs(context, trip.Id).AnyAsync());
    }

    [Fact]
    public async Task SettleAsync_WhenAmountDoesNotMatchCurrentTransfer_LeavesKeyAvailable()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var trip = await SeedTripAsync(context);
        var repository = CreateRepository(context);

        var partial = await repository.SettleAsync(trip.DebtorUserId!.Value, trip.Id,
            trip.Debt with { Amount = 250m }, "key", CancellationToken.None);
        var stale = await repository.SettleAsync(trip.DebtorUserId.Value, trip.Id,
            trip.Debt with { Amount = 750m }, "key", CancellationToken.None);

        Assert.Equal(SettlementStatus.Conflict, partial.Status);
        Assert.Equal(SettlementStatus.Conflict, stale.Status);
        Assert.False(await DebtLogs(context, trip.Id).AnyAsync());

        var full = await repository.SettleAsync(trip.DebtorUserId.Value, trip.Id, trip.Debt, "key", CancellationToken.None);
        Assert.Equal(SettlementStatus.Confirmed, full.Status);
    }

    [Theory]
    [InlineData(true, SettlementStatus.Confirmed)]
    [InlineData(false, SettlementStatus.Conflict)]
    public async Task SettleAsync_WhenTwoRequestsCompete_WritesOneSettlement(
        bool sameKey, SettlementStatus expectedSecondStatus)
    {
        await using var firstContext = CreateContext();
        var trip = await SeedTripAsync(firstContext);
        var userId = trip.DebtorUserId!.Value;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            await using var firstTransaction = await firstContext.Database.BeginTransactionAsync(timeout.Token);
            var first = await CreateRepository(firstContext).SettleAsync(userId, trip.Id, trip.Debt, "first", timeout.Token);
            Assert.Equal(SettlementStatus.Confirmed, first.Status);

            var interceptor = new FinanceLockInterceptor();
            await using var secondContext = CreateContext(interceptor);
            var second = CreateRepository(secondContext).SettleAsync(
                userId, trip.Id, trip.Debt, sameKey ? "first" : "second", timeout.Token);
            await interceptor.WaitingForLock.Task.WaitAsync(timeout.Token);
            await firstTransaction.CommitAsync(timeout.Token);

            Assert.Equal(expectedSecondStatus, (await second).Status);
            Assert.Equal(1, await DebtLogs(secondContext, trip.Id).CountAsync(timeout.Token));
        }
        finally
        {
            await using var cleanup = CreateContext();
            await using var transaction = await cleanup.Database.BeginTransactionAsync();
            var expenses = cleanup.Expenses.Where(expense => expense.TripId == trip.Id);
            await cleanup.Logs.Where(log => log.TripId == trip.Id).ExecuteDeleteAsync();
            await cleanup.ExpenseSplits
                .Where(split => expenses.Any(expense => expense.Id == split.ExpenseId))
                .ExecuteDeleteAsync();
            await expenses.ExecuteDeleteAsync();
            await cleanup.TripMembers.Where(member => member.TripId == trip.Id).ExecuteDeleteAsync();
            await cleanup.Trips.Where(entity => entity.Id == trip.Id).ExecuteDeleteAsync();
            await cleanup.Users.Where(user => user.Id == trip.OwnerUserId || user.Id == userId).ExecuteDeleteAsync();
            await transaction.CommitAsync();
        }
    }

    [Fact]
    public async Task KeyedDebtSettledIndex_RejectsDuplicateKeyInSameScope()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var trip = await SeedTripAsync(context);
        var repository = CreateRepository(context);
        var userId = trip.DebtorUserId!.Value;
        var first = await repository.SettleAsync(userId, trip.Id, trip.Debt, "key", CancellationToken.None);
        Assert.Equal(SettlementStatus.Confirmed, first.Status);

        context.Logs.Add(new Log
        {
            UserId = userId,
            TripId = trip.Id,
            FromMemberId = trip.Debt.FromMemberId,
            ToMemberId = trip.Debt.ToMemberId,
            Amount = trip.Debt.Amount,
            IdempotencyKey = "key",
            Timestamp = DateTime.UtcNow,
            ActionType = "DebtSettled",
            ActionMessage = "Повторная запись"
        });
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());

        var postgres = Assert.IsType<PostgresException>(error.InnerException);
        Assert.Equal(PostgresErrorCodes.UniqueViolation, postgres.SqlState);
        Assert.Equal("IX_logs_debt_settled_idempotency", postgres.ConstraintName);
    }

    [Fact]
    public void AddPersistence_ResolvesSettlementRepository()
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=GroupTravels_Test"
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var provider = new ServiceCollection()
            .AddPersistence(configuration)
            .BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();

        Assert.IsType<SettlementRepository>(scope.ServiceProvider.GetRequiredService<ISettlementRepository>());
    }

    private static AppDbContext CreateContext(params IInterceptor[] interceptors)
    {
        var configuration = new ConfigurationBuilder().AddUserSecrets<SettlementRepositoryTests>().Build();
        var connectionString = configuration.GetConnectionString("TestConnection")
            ?? throw new InvalidOperationException("Не настроено тестовое подключение TestConnection.");
        if (new NpgsqlConnectionStringBuilder(connectionString).Database != "GroupTravels_Test")
            throw new InvalidOperationException("Тесты разрешены только для GroupTravels_Test.");

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .AddInterceptors(interceptors)
            .Options;
        return new AppDbContext(options);
    }

    private static SettlementRepository CreateRepository(AppDbContext context) =>
        new(context, new TripRepository(context), new ExpenseRepository(context));

    private static async Task<TripFixture> SeedTripAsync(AppDbContext context, bool virtualDebtor = false)
    {
        var trip = new Trip
        {
            Name = "Поездка с долгом",
            StartDate = new DateOnly(2026, 12, 15),
            EndDate = new DateOnly(2026, 12, 18)
        };
        var owner = new TripMember
        {
            Trip = trip,
            User = CreateUser("Организатор"),
            Role = "Owner",
            Status = "Accepted"
        };
        var debtor = new TripMember
        {
            Trip = trip,
            User = virtualDebtor ? null : CreateUser("Должник"),
            VirtualName = virtualDebtor ? "Виртуальный должник" : null,
            Role = "Member",
            Status = "Accepted"
        };

        context.TripMembers.AddRange(owner, debtor);
        await context.SaveChangesAsync();

        var ownerUserId = owner.UserId!.Value;
        await new ExpenseRepository(context).CreateAsync(
            ownerUserId, trip.Id, owner.Id, "Гостиница", "Accommodation", 1000m,
            new[] { new ExpenseShare(owner.Id, 500m), new ExpenseShare(debtor.Id, 500m) },
            CancellationToken.None);

        return new TripFixture(trip.Id, ownerUserId, debtor.UserId, new SettleDebtCommand(debtor.Id, owner.Id, 500m));
    }

    private static User CreateUser(string name)
    {
        return new User
        {
            Name = name,
            Phone = $"+7993{Random.Shared.Next(1_000_000, 10_000_000)}"
        };
    }

    private static IQueryable<Log> DebtLogs(AppDbContext context, int tripId) =>
        context.Logs.AsNoTracking().Where(log => log.TripId == tripId && log.ActionType == "DebtSettled");

    private sealed record TripFixture(int Id, int OwnerUserId, int? DebtorUserId, SettleDebtCommand Debt);

    private sealed class FinanceLockInterceptor : DbCommandInterceptor
    {
        public TaskCompletionSource WaitingForLock { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("pg_advisory_xact_lock", StringComparison.Ordinal))
                WaitingForLock.TrySetResult();

            return ValueTask.FromResult(result);
        }
    }
}
