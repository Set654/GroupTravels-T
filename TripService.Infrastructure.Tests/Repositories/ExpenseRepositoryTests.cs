using System.Data.Common;
using SkiaSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Npgsql;
using TripService.Application.Expenses;
using TripService.Domain.Entities;
using TripService.Infrastructure.Persistence;
using TripService.Infrastructure.Repositories;
using Xunit;

namespace TripService.Infrastructure.Tests.Repositories;

public class ExpenseRepositoryTests
{
    private static AppDbContext CreateContext(params IInterceptor[] interceptors)
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<ExpenseRepositoryTests>()
            .Build();

        var connectionString = configuration
            .GetConnectionString("TestConnection")
            ?? throw new InvalidOperationException(
                "Не настроено тестовое подключение TestConnection.");

        var connectionBuilder =
            new NpgsqlConnectionStringBuilder(connectionString);

        if (connectionBuilder.Database != "GroupTravels_Test")
        {
            throw new InvalidOperationException(
                "Тесты разрешены только для GroupTravels_Test.");
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .AddInterceptors(interceptors)
            .Options;

        return new AppDbContext(options);
    }
    private static async Task<(int TripId, int PayerId, int MemberId, int UserId)>
    CreateTripWithMembersAsync(AppDbContext context)
    {
        var user = new User
        {
            Name = "Иван",
            Phone = $"+7999{Random.Shared.Next(1000000, 9999999)}",
            Email = $"expense_{Guid.NewGuid():N}@example.com"
        };

        var trip = new Trip
        {
            Name = "Тестовая поездка",
            StartDate = new DateOnly(2026, 12, 10),
            EndDate = new DateOnly(2026, 12, 15)
        };

        var owner = new TripMember
        {
            Trip = trip,
            User = user,
            Role = "Owner",
            Status = "Accepted"
        };

        var virtualMember = new TripMember
        {
            Trip = trip,
            VirtualName = "Алексей",
            Role = "Member",
            Status = "Accepted"
        };

        context.TripMembers.AddRange(owner, virtualMember);

        await context.SaveChangesAsync();

        return (trip.Id, owner.Id, virtualMember.Id, user.Id);
    }
    [Fact]
    public async Task CreateAsync_CreatesExpenseAndSplits()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 4500.00m),
        new ExpenseShare(memberId, 4500.01m)
    };

        var expenseId = await repository.CreateAsync(
            userId,
            tripId,
            payerId,
            "Гостиница",
            "Accommodation",
            9000.01m,
            splits,
            CancellationToken.None);

        Assert.True(expenseId > 0);

        var expense = await context.Expenses
            .AsNoTracking()
            .SingleAsync(e => e.Id == expenseId);

        Assert.Equal(tripId, expense.TripId);
        Assert.Equal(payerId, expense.PaidMemberId);
        Assert.Equal("Гостиница", expense.Title);
        Assert.Equal("Accommodation", expense.Category);
        Assert.Equal(9000.01m, expense.Amount);

        var savedSplits = await context.ExpenseSplits
            .AsNoTracking()
            .Where(s => s.ExpenseId == expenseId)
            .ToListAsync();

        Assert.Equal(2, savedSplits.Count);

        var payerSplit = Assert.Single(
            savedSplits, s => s.MemberId == payerId);

        var memberSplit = Assert.Single(
            savedSplits, s => s.MemberId == memberId);

        Assert.Equal(4500.00m, payerSplit.ShareAmount);
        Assert.Equal(4500.01m, memberSplit.ShareAmount);

        Assert.Equal(
            expense.Amount,
            savedSplits.Sum(s => s.ShareAmount));
        var log = await context.Logs
            .AsNoTracking()
            .SingleAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated");

        Assert.Equal(userId, log.UserId);
        Assert.Equal(tripId, log.TripId);
        Assert.Equal("ExpenseCreated", log.ActionType);
        Assert.Equal("Добавление расхода «Гостиница»", log.ActionMessage);
        Assert.Equal(9000.01m, log.Amount);

        Assert.Null(log.FromMemberId);
        Assert.Null(log.ToMemberId);

        Assert.Equal(DateTimeKind.Utc, log.Timestamp.Kind);
    }
    [Fact]
    public async Task CreateAsync_WhenSplitsSumDoesNotMatch_ThrowsException()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();
        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 4000m),
        new ExpenseShare(memberId, 4000m)
    };

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                payerId,
                "Гостиница",
                "Accommodation",
                9000m,
                splits,
                CancellationToken.None));

        Assert.Equal("splits", exception.ParamName);

        var expenseExists = await context.Expenses
            .AnyAsync(e => e.TripId == tripId);

        Assert.False(expenseExists);

        var splitsExist = await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId);

        Assert.False(splitsExist);
        var logExists = await context.Logs
            .AnyAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated");

        Assert.False(logExists);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(-1000)]
    public async Task CreateAsync_WhenTotalAmountIsNotPositive_ThrowsException(
    int invalidAmount)
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 500m),
        new ExpenseShare(memberId, 500m)
    };

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                payerId,
                "Гостиница",
                "Accommodation",
                invalidAmount,
                splits,
                CancellationToken.None));

        Assert.Equal("totalAmount", exception.ParamName);

        Assert.False(await context.Expenses
            .AnyAsync(e => e.TripId == tripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated"));
    }
    [Fact]
    public async Task CreateAsync_WhenShareIsNegative_ThrowsException()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 1500m),
        new ExpenseShare(memberId, -500m)
    };

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                payerId,
                "Гостиница",
                "Accommodation",
                1000m,
                splits,
                CancellationToken.None));

        Assert.Equal("splits", exception.ParamName);

        Assert.False(await context.Expenses
            .AnyAsync(e => e.TripId == tripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated"));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateAsync_WhenAmountHasInvalidPrecision_ThrowsException(
    bool invalidTotal)
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        decimal totalAmount = invalidTotal
            ? 1000.001m
            : 1000m;

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(
            payerId,
            invalidTotal ? 500m : 500.001m),

        new ExpenseShare(
            memberId,
            invalidTotal ? 500.001m : 499.999m)
    };

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                payerId,
                "Гостиница",
                "Accommodation",
                totalAmount,
                splits,
                CancellationToken.None));

        Assert.Equal(
            invalidTotal ? "totalAmount" : "splits",
            exception.ParamName);

        Assert.False(await context.Expenses
            .AnyAsync(e => e.TripId == tripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated"));
    }
    [Fact]
    public async Task CreateAsync_WhenMembersAreDuplicated_ThrowsException()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 500m),
        new ExpenseShare(memberId, 250m),
        new ExpenseShare(memberId, 250m)
    };

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                payerId,
                "Гостиница",
                "Accommodation",
                1000m,
                splits,
                CancellationToken.None));

        Assert.Equal("splits", exception.ParamName);

        Assert.False(await context.Expenses
            .AnyAsync(e => e.TripId == tripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated"));
    }
    [Fact]
    public async Task CreateAsync_WhenMemberBelongsToAnotherTrip_ThrowsException()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var (otherTripId, _, otherMemberId, _) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        Assert.NotEqual(tripId, otherTripId);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 500m),
        new ExpenseShare(otherMemberId, 500m)
    };

        await Assert.ThrowsAsync<ArgumentException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                payerId,
                "Гостиница",
                "Accommodation",
                1000m,
                splits,
                CancellationToken.None));

        Assert.False(await context.Expenses
            .AnyAsync(e =>
                e.TripId == tripId ||
                e.TripId == otherTripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId ||
                s.MemberId == otherMemberId));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                (l.TripId == tripId ||
                 l.TripId == otherTripId) &&
                l.ActionType == "ExpenseCreated"));
    }
    [Fact]
    public async Task CreateAsync_WhenMemberIsPending_ThrowsException()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var pendingUser = new User
        {
            Name = "Приглашённый пользователь",
            Phone = $"+7999{Random.Shared.Next(1000000, 9999999)}",
            Email = $"pending_{Guid.NewGuid():N}@example.com"
        };

        var pendingMember = new TripMember
        {
            TripId = tripId,
            User = pendingUser,
            Role = "Member",
            Status = "Pending"
        };

        context.TripMembers.Add(pendingMember);

        await context.SaveChangesAsync();

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 500m),
        new ExpenseShare(pendingMember.Id, 500m)
    };

        await Assert.ThrowsAsync<ArgumentException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                payerId,
                "Гостиница",
                "Accommodation",
                1000m,
                splits,
                CancellationToken.None));

        Assert.False(await context.Expenses
            .AnyAsync(e => e.TripId == tripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId ||
                s.MemberId == pendingMember.Id));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated"));
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateAsync_WhenPayerIsInvalid_ThrowsException(
    bool payerPending)
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var (otherTripId, otherPayerId, _, otherUserId) =
            await CreateTripWithMembersAsync(context);

        int invalidPayerId = otherPayerId;

        if (payerPending)
        {
            var pendingMember = new TripMember
            {
                TripId = tripId,
                UserId = otherUserId,
                Role = "Member",
                Status = "Pending"
            };

            context.TripMembers.Add(pendingMember);

            await context.SaveChangesAsync();

            invalidPayerId = pendingMember.Id;
        }

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 500m),
        new ExpenseShare(memberId, 500m)
    };

        await Assert.ThrowsAsync<ArgumentException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                invalidPayerId,
                "Гостиница",
                "Accommodation",
                1000m,
                splits,
                CancellationToken.None));

        Assert.False(await context.Expenses
            .AnyAsync(e =>
                e.TripId == tripId ||
                e.TripId == otherTripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId ||
                s.MemberId == invalidPayerId));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                (l.TripId == tripId ||
                 l.TripId == otherTripId) &&
                l.ActionType == "ExpenseCreated"));
    }
    [Fact]
    public async Task CreateAsync_WhenDatabaseSaveFails_RollsBackAllRecords()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        await context.Database.ExecuteSqlRawAsync(
            """
        ALTER TABLE expense_splits
        ADD CONSTRAINT ck_test_expense_atomicity
        CHECK (share_amount <> 500.01) NOT VALID;
        """);

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 500.01m),
        new ExpenseShare(memberId, 499.99m)
    };

        var exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                payerId,
                "Гостиница",
                "Accommodation",
                1000m,
                splits,
                CancellationToken.None));

        var postgresException =
            Assert.IsType<PostgresException>(
                exception.InnerException);

        Assert.Equal(
            PostgresErrorCodes.CheckViolation,
            postgresException.SqlState);

        Assert.Equal(
            "ck_test_expense_atomicity",
            postgresException.ConstraintName);

        context.ChangeTracker.Clear();

        Assert.False(await context.Expenses
            .AnyAsync(e => e.TripId == tripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated"));
    }
    [Fact]
    public async Task ReceiptThumbnail_IsReturnedOnlyToAcceptedMembersOfTheExpenseTrip()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (tripId, payerId, memberId, userId) = await CreateTripWithMembersAsync(context);
        var (otherTripId, _, _, otherUserId) = await CreateTripWithMembersAsync(context);

        var thumbnail = await MakeReceiptThumbnailAsync();
        var repo = new ExpenseRepository(context);
        int expenseId = await repo.CreateAsync(userId, tripId, payerId, "Кафе", "Food", 100m,
            new[] { new ExpenseShare(memberId, 100m) }, default, thumbnail);
        int manualId = await repo.CreateAsync(userId, tripId, payerId, "Такси", "Transport", 100m,
            new[] { new ExpenseShare(memberId, 100m) }, default);

        var items = await repo.ListAsync(tripId, default);
        Assert.Equal($"/api/trips/{tripId}/expenses/{expenseId}/receipt",
            Assert.Single(items, e => e.ExpenseId == expenseId).ReceiptThumbnailUrl);
        Assert.Null(Assert.Single(items, e => e.ExpenseId == manualId).ReceiptThumbnailUrl);

        Assert.Equal(thumbnail, await repo.GetReceiptThumbnailAsync(userId, tripId, expenseId, default));
        Assert.Null(await repo.GetReceiptThumbnailAsync(userId, tripId, manualId, default));
        Assert.Null(await repo.GetReceiptThumbnailAsync(otherUserId, tripId, expenseId, default));
        Assert.Null(await repo.GetReceiptThumbnailAsync(otherUserId, otherTripId, expenseId, default));

        var guest = new TripMember
        {
            TripId = tripId, UserId = otherUserId, Role = "Member", Status = "Pending"
        };
        context.TripMembers.Add(guest);
        await context.SaveChangesAsync();
        Assert.Null(await repo.GetReceiptThumbnailAsync(otherUserId, tripId, expenseId, default));

        guest.Status = "Accepted";
        await context.SaveChangesAsync();
        Assert.Equal(thumbnail, await repo.GetReceiptThumbnailAsync(otherUserId, tripId, expenseId, default));

        guest.Status = "Declined";
        await context.SaveChangesAsync();
        Assert.Null(await repo.GetReceiptThumbnailAsync(otherUserId, tripId, expenseId, default));
    }

    private static async Task<byte[]> MakeReceiptThumbnailAsync()
    {
        using var source = new SKBitmap(16, 8);
        source.Erase(SKColors.White);
        using var data = source.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("Failed to encode test receipt.");
        using var stream = new MemoryStream(data.ToArray());
        return await new TripService.Infrastructure.Receipts.ReceiptThumbnailGenerator()
            .GenerateAsync(stream, default);
    }

    [Fact]
    public async Task ListAsync_ReturnsExpensesWithSplits()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        var hotelId = await repository.CreateAsync(
            userId,
            tripId,
            payerId,
            "Гостиница",
            "Accommodation",
            9000m,
            new List<ExpenseShare>
            {
            new ExpenseShare(payerId, 4500m),
            new ExpenseShare(memberId, 4500m)
            },
            CancellationToken.None);

        var taxiId = await repository.CreateAsync(
            userId,
            tripId,
            memberId,
            "Такси",
            "Transport",
            1200m,
            new List<ExpenseShare>
            {
            new ExpenseShare(payerId, 700m),
            new ExpenseShare(memberId, 500m)
            },
            CancellationToken.None);

        context.ChangeTracker.Clear();

        var expenses = await repository.ListAsync(
            tripId,
            CancellationToken.None);

        Assert.Equal(2, expenses.Count);

        var hotel = Assert.Single(
            expenses, e => e.ExpenseId == hotelId);

        Assert.Equal(tripId, hotel.TripId);
        Assert.Equal(payerId, hotel.PaidByMemberId);
        Assert.Equal("Гостиница", hotel.Title);
        Assert.Equal("Accommodation", hotel.Category);
        Assert.Equal(9000m, hotel.TotalAmount);
        Assert.Equal(DateTimeKind.Utc, hotel.CreatedAtUtc.Kind);

        Assert.Equal(2, hotel.Splits.Count);

        Assert.Equal(4500m, Assert.Single(
            hotel.Splits, s => s.MemberId == payerId).ShareAmount);

        Assert.Equal(4500m, Assert.Single(
            hotel.Splits, s => s.MemberId == memberId).ShareAmount);

        var taxi = Assert.Single(
            expenses, e => e.ExpenseId == taxiId);

        Assert.Equal(tripId, taxi.TripId);
        Assert.Equal(memberId, taxi.PaidByMemberId);
        Assert.Equal("Такси", taxi.Title);
        Assert.Equal("Transport", taxi.Category);
        Assert.Equal(1200m, taxi.TotalAmount);
        Assert.Equal(DateTimeKind.Utc, taxi.CreatedAtUtc.Kind);

        Assert.Equal(2, taxi.Splits.Count);

        Assert.Equal(700m, Assert.Single(
            taxi.Splits, s => s.MemberId == payerId).ShareAmount);

        Assert.Equal(500m, Assert.Single(
            taxi.Splits, s => s.MemberId == memberId).ShareAmount);
    }
    [Fact]
    public async Task ListAsync_ReturnsOnlyRequestedTripExpenses()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var (otherTripId, otherPayerId, otherMemberId, otherUserId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        var hotelId = await repository.CreateAsync(
            userId,
            tripId,
            payerId,
            "Гостиница",
            "Accommodation",
            9000m,
            new List<ExpenseShare>
            {
            new ExpenseShare(payerId, 4500m),
            new ExpenseShare(memberId, 4500m)
            },
            CancellationToken.None);

        var restaurantId = await repository.CreateAsync(
            otherUserId,
            otherTripId,
            otherPayerId,
            "Ресторан",
            "Food",
            3000m,
            new List<ExpenseShare>
            {
            new ExpenseShare(otherPayerId, 1500m),
            new ExpenseShare(otherMemberId, 1500m)
            },
            CancellationToken.None);

        context.ChangeTracker.Clear();

        var expenses = await repository.ListAsync(
            tripId,
            CancellationToken.None);

        var expense = Assert.Single(expenses);

        Assert.Equal(hotelId, expense.ExpenseId);
        Assert.Equal(tripId, expense.TripId);
        Assert.Equal(9000m, expense.TotalAmount);

        Assert.DoesNotContain(
            expenses,
            e => e.ExpenseId == restaurantId);

        var otherExpenses = await repository.ListAsync(
            otherTripId,
            CancellationToken.None);

        var otherExpense = Assert.Single(otherExpenses);

        Assert.Equal(restaurantId, otherExpense.ExpenseId);
        Assert.Equal(otherTripId, otherExpense.TripId);
        Assert.Equal(3000m, otherExpense.TotalAmount);

        Assert.DoesNotContain(
            otherExpenses,
            e => e.ExpenseId == hotelId);
    }
    [Fact]
    public async Task GetBalanceSourceAsync_ReturnsMembersAndExpenses()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var user = await context.Users
            .SingleAsync(u => u.Id == userId);

        user.Name = "Иван";
        user.TbankPaymentUrl = "https://example.com/payment";

        foreach (var status in new[] { "Pending", "Declined" })
        {
            context.TripMembers.Add(new TripMember
            {
                TripId = tripId,
                User = new User
                {
                    Name = $"Приглашённый участник ({status})",
                    Phone = $"+7994{Random.Shared.Next(1_000_000, 10_000_000)}"
                },
                Role = "Member",
                Status = status
            });
        }


        await context.SaveChangesAsync();

        var repository = new ExpenseRepository(context);

        await repository.CreateAsync(
            userId,
            tripId,
            payerId,
            "Гостиница",
            "Accommodation",
            9000m,
            new List<ExpenseShare>
            {
            new ExpenseShare(payerId, 4500m),
            new ExpenseShare(memberId, 4500m)
            },
            CancellationToken.None);

        context.ChangeTracker.Clear();

        var source = await repository.GetBalanceSourceAsync(
            tripId,
            CancellationToken.None);

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(2, source.Members.Count);

        var owner = Assert.Single(
            source.Members, m => m.MemberId == payerId);

        Assert.Equal("Иван", owner.Name);

        Assert.Equal(
            "https://example.com/payment",
            owner.TbankPaymentUrl);

        var virtualMember = Assert.Single(
            source.Members, m => m.MemberId == memberId);

        Assert.Equal("Алексей", virtualMember.Name);
        Assert.Null(virtualMember.TbankPaymentUrl);

        var expense = Assert.Single(source.Expenses);

        Assert.Equal(payerId, expense.PaidByMemberId);
        Assert.Equal(9000m, expense.TotalAmount);

        Assert.Equal(2, expense.Splits.Count);

        Assert.Equal(4500m, Assert.Single(
            expense.Splits,
            s => s.MemberId == payerId).ShareAmount);

        Assert.Equal(4500m, Assert.Single(
            expense.Splits,
            s => s.MemberId == memberId).ShareAmount);

        Assert.Empty(source.Settlements);
    }
    [Fact]
    public async Task GetBalanceSourceAsync_WhenWriteCommitsDuringRead_ReturnsOneSnapshot()
    {
        await using var writerContext = CreateContext();
        var (tripId, payerId, memberId, userId) = await CreateTripWithMembersAsync(writerContext);

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var interceptor = new CommitBeforeExpensesInterceptor(async ct =>
            {
                await using var transaction = await writerContext.Database.BeginTransactionAsync(ct);
                await new ExpenseRepository(writerContext).CreateAsync(
                    userId, tripId, payerId, "Гостиница", "Accommodation", 1000m,
                    new[] { new ExpenseShare(payerId, 500m), new ExpenseShare(memberId, 500m) }, ct);
                writerContext.Logs.Add(new Log
                {
                    UserId = userId,
                    TripId = tripId,
                    ActionType = "DebtSettled",
                    ActionMessage = "Погашение долга",
                    FromMemberId = memberId,
                    ToMemberId = payerId,
                    Amount = 500m,
                    Timestamp = DateTime.UtcNow
                });
                await writerContext.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            });

            await using var readerContext = CreateContext(interceptor);
            var repository = new ExpenseRepository(readerContext);
            var snapshot = await repository.GetBalanceSourceAsync(tripId, timeout.Token);

            Assert.True(interceptor.HasCommitted);
            Assert.Equal(2, snapshot.Members.Count);
            Assert.Empty(snapshot.Expenses);
            Assert.Empty(snapshot.Settlements);
            Assert.Null(readerContext.Database.CurrentTransaction);

            var latest = await repository.GetBalanceSourceAsync(tripId, timeout.Token);
            Assert.Equal(1000m, Assert.Single(latest.Expenses).TotalAmount);
            Assert.Equal(new SettlementRecord(memberId, payerId, 500m), Assert.Single(latest.Settlements));
        }
        finally
        {
            await DeleteTripFixtureAsync(tripId, userId);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GetBalanceSourceAsync_WhenExpenseReferencesNonAcceptedMember_Throws(bool changePayerStatus)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (tripId, payerId, memberId, userId) = await CreateTripWithMembersAsync(context);
        var repository = new ExpenseRepository(context);

        await repository.CreateAsync(
            userId, tripId, payerId, "Гостиница", "Accommodation", 1000m,
            new[] { new ExpenseShare(memberId, 1000m) }, CancellationToken.None);

        var changedMemberId = changePayerStatus ? payerId : memberId;
        await context.TripMembers.Where(member => member.Id == changedMemberId)
            .ExecuteUpdateAsync(update => update.SetProperty(member => member.Status, "Declined"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => repository.GetBalanceSourceAsync(tripId, CancellationToken.None));
    }

    [Fact]
    public async Task GetBalanceSourceAsync_ReturnsDebtSettlements()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        await repository.CreateAsync(
            userId,
            tripId,
            payerId,
            "Гостиница",
            "Accommodation",
            9000m,
            new List<ExpenseShare>
            {
            new ExpenseShare(payerId, 4500m),
            new ExpenseShare(memberId, 4500m)
            },
            CancellationToken.None);

        var settlement = new Log
        {
            UserId = userId,
            TripId = tripId,
            ActionType = "DebtSettled",
            ActionMessage = "Погашение долга",
            FromMemberId = memberId,
            ToMemberId = payerId,
            Amount = 2000m,
            Timestamp = DateTime.UtcNow
        };

        context.Logs.Add(settlement);

        await context.SaveChangesAsync();

        context.ChangeTracker.Clear();

        var source = await repository.GetBalanceSourceAsync(
            tripId,
            CancellationToken.None);

        Assert.Equal(2, source.Members.Count);

        Assert.Single(source.Expenses);

        var result = Assert.Single(source.Settlements);

        Assert.Equal(memberId, result.FromMemberId);
        Assert.Equal(payerId, result.ToMemberId);
        Assert.Equal(2000m, result.Amount);
    }
    [Fact]
    public async Task GetBalanceSourceAsync_FiltersSettlementsByTripAndActionType()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        var (otherTripId, otherPayerId, otherMemberId, otherUserId) =
            await CreateTripWithMembersAsync(context);

        var validSettlement = new Log
        {
            UserId = userId,
            TripId = tripId,
            ActionType = "DebtSettled",
            ActionMessage = "Погашение долга",
            FromMemberId = memberId,
            ToMemberId = payerId,
            Amount = 2000m,
            Timestamp = DateTime.UtcNow
        };

        var otherAction = new Log
        {
            UserId = userId,
            TripId = tripId,
            ActionType = "TestOtherAction",
            ActionMessage = "Тестовое действие",
            FromMemberId = memberId,
            ToMemberId = payerId,
            Amount = 500m,
            Timestamp = DateTime.UtcNow
        };

        var otherSettlement = new Log
        {
            UserId = otherUserId,
            TripId = otherTripId,
            ActionType = "DebtSettled",
            ActionMessage = "Погашение долга",
            FromMemberId = otherMemberId,
            ToMemberId = otherPayerId,
            Amount = 1000m,
            Timestamp = DateTime.UtcNow
        };

        context.Logs.AddRange(
            validSettlement,
            otherAction,
            otherSettlement);

        await context.SaveChangesAsync();

        context.ChangeTracker.Clear();

        var repository = new ExpenseRepository(context);

        var source = await repository.GetBalanceSourceAsync(
            tripId,
            CancellationToken.None);

        var settlement = Assert.Single(source.Settlements);

        Assert.Equal(memberId, settlement.FromMemberId);
        Assert.Equal(payerId, settlement.ToMemberId);
        Assert.Equal(2000m, settlement.Amount);

        Assert.Equal(2, source.Members.Count);

        Assert.Contains(
            source.Members, m => m.MemberId == payerId);

        Assert.Contains(
            source.Members, m => m.MemberId == memberId);

        Assert.DoesNotContain(
            source.Members, m => m.MemberId == otherPayerId);

        Assert.DoesNotContain(
            source.Members, m => m.MemberId == otherMemberId);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateAsync_WhenInitiatorHasNoAccess_ThrowsException(
    bool isPending)
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, _) =
            await CreateTripWithMembersAsync(context);

        var outsider = new User
        {
            Name = "Посторонний пользователь",
            Phone = $"+7999{Random.Shared.Next(1000000, 9999999)}",
            Email = $"outsider_{Guid.NewGuid():N}@example.com"
        };

        context.Users.Add(outsider);

        await context.SaveChangesAsync();

        if (isPending)
        {
            var pendingMember = new TripMember
            {
                TripId = tripId,
                UserId = outsider.Id,
                Role = "Member",
                Status = "Pending"
            };

            context.TripMembers.Add(pendingMember);

            await context.SaveChangesAsync();
        }

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 500m),
        new ExpenseShare(memberId, 500m)
    };

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => repository.CreateAsync(
                outsider.Id,
                tripId,
                payerId,
                "Гостиница",
                "Accommodation",
                1000m,
                splits,
                CancellationToken.None));

        Assert.False(await context.Expenses
            .AnyAsync(e => e.TripId == tripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated"));
    }
    [Fact]
    public async Task CreateAsync_WhenTripIsLocked_BlocksConcurrentRequest()
    {
        await using var firstContext = CreateContext();

        await using var firstTransaction =
            await firstContext.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(firstContext);

        var firstRepository = new ExpenseRepository(firstContext);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 500m),
        new ExpenseShare(memberId, 500m)
    };

        await firstRepository.CreateAsync(
            userId,
            tripId,
            payerId,
            "Гостиница",
            "Accommodation",
            1000m,
            splits,
            CancellationToken.None);

        await using var secondContext = CreateContext();

        await using var secondTransaction =
            await secondContext.Database.BeginTransactionAsync();

        await secondContext.Database.ExecuteSqlRawAsync(
            "SET LOCAL lock_timeout = '1s';");

        var secondRepository = new ExpenseRepository(secondContext);

        var exception = await Assert.ThrowsAsync<PostgresException>(
            () => secondRepository.CreateAsync(
                userId,
                tripId,
                payerId,
                "Такси",
                "Transport",
                1000m,
                splits,
                CancellationToken.None));

        Assert.Equal(
            PostgresErrorCodes.LockNotAvailable,
            exception.SqlState);

        await secondTransaction.RollbackAsync();
        await firstTransaction.RollbackAsync();

        await using var thirdContext = CreateContext();

        await using var thirdTransaction =
            await thirdContext.Database.BeginTransactionAsync();

        await thirdContext.Database.ExecuteSqlRawAsync(
            "SET LOCAL lock_timeout = '1s';");

        await TripFinanceLock.AcquireAsync(
            thirdContext,
            tripId,
            CancellationToken.None);

        await thirdTransaction.RollbackAsync();
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateAsync_WithoutExternalTransaction_CommitsAllRecords(bool withReceipt)
    {
        int tripId;
        int payerId;
        int memberId;
        int userId;

        await using (var setupContext = CreateContext())
        {
            await using var setupTransaction =
                await setupContext.Database.BeginTransactionAsync();

            (tripId, payerId, memberId, userId) =
                await CreateTripWithMembersAsync(setupContext);

            await setupTransaction.CommitAsync();
        }

        try
        {
            int expenseId;
            var thumbnail = withReceipt ? await MakeReceiptThumbnailAsync() : null;

            await using (var context = CreateContext())
            {
                Assert.Null(context.Database.CurrentTransaction);

                var repository = new ExpenseRepository(context);

                expenseId = await repository.CreateAsync(
                    userId,
                    tripId,
                    payerId,
                    "Гостиница",
                    "Accommodation",
                    1000m,
                    new List<ExpenseShare>
                    {
                    new ExpenseShare(payerId, 500m),
                    new ExpenseShare(memberId, 500m)
                    },
                    CancellationToken.None, thumbnail);

                Assert.Null(context.Database.CurrentTransaction);
            }

            await using var verificationContext = CreateContext();

            var expense = await verificationContext.Expenses
                .AsNoTracking()
                .SingleAsync(e => e.Id == expenseId);

            Assert.Equal(tripId, expense.TripId);
            Assert.Equal(1000m, expense.Amount);
            Assert.Equal(thumbnail, expense.ReceiptThumbnail);
            Assert.Null(expense.ReceiptPhotoUrl);

            var splits = await verificationContext.ExpenseSplits
                .AsNoTracking()
                .Where(s => s.ExpenseId == expenseId)
                .ToListAsync();

            Assert.Equal(2, splits.Count);
            Assert.Equal(1000m, splits.Sum(s => s.ShareAmount));

            var log = await verificationContext.Logs
                .AsNoTracking()
                .SingleAsync(l =>
                    l.TripId == tripId &&
                    l.ActionType == "ExpenseCreated");

            Assert.Equal(userId, log.UserId);
            Assert.Equal(1000m, log.Amount);
        }
        finally
        {
            await DeleteTripFixtureAsync(tripId, userId);
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CreateAsync_WhenLogSaveFails_RollsBackAllRecords(bool withReceipt)
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId, userId) =
            await CreateTripWithMembersAsync(context);

        await context.Database.ExecuteSqlRawAsync(
            """
        ALTER TABLE logs
        ADD CONSTRAINT ck_test_expense_log_atomicity
        CHECK (
            action_type <> 'ExpenseCreated'
            OR action_message <> 'Добавление расхода «EXP-019»'
        ) NOT VALID;
        """);

        var repository = new ExpenseRepository(context);
        var thumbnail = withReceipt ? await MakeReceiptThumbnailAsync() : null;

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 500m),
        new ExpenseShare(memberId, 500m)
    };

        var exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => repository.CreateAsync(
                userId,
                tripId,
                payerId,
                "EXP-019",
                "Accommodation",
                1000m,
                splits,
                CancellationToken.None, thumbnail));

        var postgresException =
            Assert.IsType<PostgresException>(
                exception.InnerException);

        Assert.Equal(
            PostgresErrorCodes.CheckViolation,
            postgresException.SqlState);

        Assert.Equal(
            "ck_test_expense_log_atomicity",
            postgresException.ConstraintName);

        context.ChangeTracker.Clear();

        Assert.False(await context.Expenses
            .AnyAsync(e => e.TripId == tripId));

        Assert.False(await context.ExpenseSplits
            .AnyAsync(s =>
                s.MemberId == payerId ||
                s.MemberId == memberId));

        Assert.False(await context.Logs
            .AnyAsync(l =>
                l.TripId == tripId &&
                l.ActionType == "ExpenseCreated"));
    }

    private sealed class CommitBeforeExpensesInterceptor(Func<CancellationToken, Task> commit)
        : DbCommandInterceptor
    {
        public bool HasCommitted { get; private set; }

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!HasCommitted && command.CommandText.Contains("FROM expenses AS", StringComparison.Ordinal))
            {
                await commit(cancellationToken);
                HasCommitted = true;
            }

            return result;
        }
    }

    private static async Task DeleteTripFixtureAsync(int tripId, int userId)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();

        var expenses = context.Expenses.Where(expense => expense.TripId == tripId);
        await context.Logs.Where(log => log.TripId == tripId).ExecuteDeleteAsync();
        await context.ExpenseSplits
            .Where(split => expenses.Any(expense => expense.Id == split.ExpenseId))
            .ExecuteDeleteAsync();
        await expenses.ExecuteDeleteAsync();
        await context.TripMembers.Where(member => member.TripId == tripId).ExecuteDeleteAsync();
        await context.Trips.Where(trip => trip.Id == tripId).ExecuteDeleteAsync();
        await context.Users.Where(user => user.Id == userId).ExecuteDeleteAsync();

        await transaction.CommitAsync();
    }
}
