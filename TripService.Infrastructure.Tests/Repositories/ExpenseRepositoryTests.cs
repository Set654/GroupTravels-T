using Microsoft.EntityFrameworkCore;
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
    private static AppDbContext CreateContext()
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
            .Options;

        return new AppDbContext(options);
    }
    private static async Task<(int TripId, int PayerId, int MemberId)>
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

        return (trip.Id, owner.Id, virtualMember.Id);
    }
    [Fact]
    public async Task CreateAsync_CreatesExpenseAndSplits()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 4500.00m),
        new ExpenseShare(memberId, 4500.01m)
    };

        var expenseId = await repository.CreateAsync(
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
    }
    [Fact]
    public async Task CreateAsync_WhenSplitsSumDoesNotMatch_ThrowsException()
    {
        await using var context = CreateContext();

        await using var transaction =
            await context.Database.BeginTransactionAsync();

        var (tripId, payerId, memberId) =
            await CreateTripWithMembersAsync(context);

        var repository = new ExpenseRepository(context);

        var splits = new List<ExpenseShare>
    {
        new ExpenseShare(payerId, 4000m),
        new ExpenseShare(memberId, 4000m)
    };

        var exception = await Assert.ThrowsAsync<ArgumentException>(
            () => repository.CreateAsync(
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
    }
}