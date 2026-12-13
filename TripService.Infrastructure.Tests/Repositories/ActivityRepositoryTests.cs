using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using TripService.Application.Activities;
using TripService.Domain.Entities;
using TripService.Infrastructure.Persistence;
using TripService.Infrastructure.Repositories;

namespace TripService.Infrastructure.Tests.Repositories;

public class ActivityRepositoryTests
{
    private static readonly CreateActivityCommand Flight = new(
        "Перелёт MOW — LED",
        "Flight",
        "Рейс SU 1234",
        "MOW — LED",
        "https://www.aviasales.ru/search/MOW1512LED1",
        new DateTime(2026, 12, 15, 7, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task CreateAsync_WhenMemberIsAccepted_PersistsActivityAndLog()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (tripId, userId) = await SeedTripAsync(context);
        var repository = new ActivityRepository(context, new TripRepository(context));

        var activityId = await repository.CreateAsync(userId, tripId, Flight, CancellationToken.None);

        var activity = Assert.Single(await repository.ListAsync(tripId, CancellationToken.None));
        Assert.Equivalent(new ActivityInfo(
            activityId, tripId, Flight.Title!, Flight.Type!, Flight.Description,
            Flight.Location!, Flight.SourceUrl, Flight.ScheduledAt), activity, strict: true);
        Assert.Empty(activity.Attributions);
        Assert.Equal(DateTimeKind.Utc, activity.ScheduledAt!.Value.Kind);

        var log = await context.Logs.AsNoTracking().SingleAsync(log => log.TripId == tripId);
        Assert.Equal(userId, log.UserId);
        Assert.Equal("ActivityAdded", log.ActionType);
        Assert.Contains(Flight.Title!, log.ActionMessage);
        Assert.Equal(DateTimeKind.Utc, log.Timestamp.Kind);
    }

    [Fact]
    public async Task CreateAndListAsync_RoundTripsAttributionsFromJsonb()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (tripId, userId) = await SeedTripAsync(context);
        var trips = new TripRepository(context);
        var service = new ActivityService(new ActivityRepository(context, trips), trips);
        var command = new CreateActivityCommand(
            "Место в поездке", "Sight", "Описание места", "Томск", null, null,
            [
                new(" Geoapify ", "https://www.geoapify.com/"),
                new("OpenStreetMap contributors", "https://www.openstreetmap.org/copyright")
            ]);

        var activityId = await service.CreateAsync(userId, tripId, command, CancellationToken.None);
        context.ChangeTracker.Clear();
        var activity = Assert.Single((await service.ListAsync(userId, tripId, CancellationToken.None))!);
        var columnKind = await context.Database.SqlQuery<string>(
            $"SELECT pg_typeof(attributions)::text AS \"Value\" FROM trip_activity WHERE activity_id = {activityId}")
            .SingleAsync();

        Assert.Equal(activityId, activity.ActivityId);
        Assert.Equal("jsonb", columnKind);
        Assert.Equal(new[]
        {
            new ActivityAttribution("Geoapify", "https://www.geoapify.com/"),
            new ActivityAttribution("OpenStreetMap contributors", "https://www.openstreetmap.org/copyright")
        }, activity.Attributions);
    }

    [Fact]
    public async Task ListAsync_WhenRowOmitsColumn_ReadsDatabaseDefault()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (tripId, _) = await SeedTripAsync(context);
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO trip_activity (trip_id, title, type, location) VALUES ({tripId}, 'Поездка', 'Sight', 'Томск')");
        var repository = new ActivityRepository(context, new TripRepository(context));

        var activity = Assert.Single(await repository.ListAsync(tripId, CancellationToken.None));

        Assert.Equal("Поездка", activity.Title);
        Assert.Empty(activity.Attributions);
    }

    [Theory]
    [InlineData(null, "https://www.geoapify.com/")]
    [InlineData("  ", "https://www.geoapify.com/")]
    [InlineData("Geoapify", null)]
    [InlineData("Geoapify", "http://www.geoapify.com/")]
    [InlineData("Geoapify", "https://www.geoapify.com:8080/")]
    public async Task CreateAsync_WhenAttributionIsInvalid_RejectsWithoutWriting(string? name, string? url)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (tripId, userId) = await SeedTripAsync(context);
        var repository = new ActivityRepository(context, new TripRepository(context));
        var command = Flight with { Attributions = [new(name, url)] };

        var error = await Assert.ThrowsAsync<ActivityValidationException>(
            () => repository.CreateAsync(userId, tripId, command, CancellationToken.None));

        Assert.Equal("INVALID_ACTIVITY_ATTRIBUTIONS", error.Code);
        Assert.False(await context.TripActivities.AnyAsync(activity => activity.TripId == tripId));
        Assert.False(await context.Logs.AnyAsync(log => log.TripId == tripId));
    }

    [Fact]
    public void ValidateAttributions_EnforcesSizeLimitsAndRejectsNullElements()
    {
        const string url = "https://www.geoapify.com/";
        var valid = new ActivityAttributionInput(new string('a', 200), url);
        Assert.Equal(10, ActivityAttributionValidator.Normalize(Enumerable.Repeat(valid, 10).ToArray()).Count);
        Assert.Throws<ActivityValidationException>(
            () => ActivityAttributionValidator.Normalize(Enumerable.Repeat(valid, 11).ToArray()));
        Assert.Throws<ActivityValidationException>(
            () => ActivityAttributionValidator.Normalize([new(new string('a', 201), url)]));
        Assert.Throws<ActivityValidationException>(
            () => ActivityAttributionValidator.Normalize([null]));
    }

    [Fact]
    public async Task ListAsync_ReturnsOnlyTripActivitiesInTimelineOrder()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (tripId, userId) = await SeedTripAsync(context);
        var (otherTripId, otherUserId) = await SeedTripAsync(context);
        var repository = new ActivityRepository(context, new TripRepository(context));
        var undatedFlight = Flight with { ScheduledAt = null, SourceUrl = null };
        var laterFlight = Flight with { ScheduledAt = Flight.ScheduledAt!.Value.AddHours(1) };

        var undatedId = await repository.CreateAsync(userId, tripId, undatedFlight, CancellationToken.None);
        var laterId = await repository.CreateAsync(userId, tripId, laterFlight, CancellationToken.None);
        var firstId = await repository.CreateAsync(userId, tripId, Flight, CancellationToken.None);
        var secondId = await repository.CreateAsync(userId, tripId, Flight, CancellationToken.None);
        await repository.CreateAsync(otherUserId, otherTripId, Flight, CancellationToken.None);

        var timeline = await repository.ListAsync(tripId, CancellationToken.None);

        Assert.Equal(new[] { firstId, secondId, laterId, undatedId }, timeline.Select(item => item.ActivityId));
        Assert.Null(timeline[^1].ScheduledAt);
        Assert.Null(timeline[^1].SourceUrl);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Declined")]
    [InlineData(null)]
    public async Task CreateAsync_WhenUserHasNoAccess_DoesNotWrite(string? membershipStatus)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (tripId, userId) = await SeedTripAsync(context, membershipStatus);
        var repository = new ActivityRepository(context, new TripRepository(context));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => repository.CreateAsync(userId, tripId, Flight, CancellationToken.None));

        Assert.False(await context.TripActivities.AnyAsync(activity => activity.TripId == tripId));
        Assert.False(await context.Logs.AnyAsync(log => log.TripId == tripId));
    }

    [Fact]
    public async Task CreateAsync_WhenLogSaveFails_RollsBackAndAllowsRetry()
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var (tripId, userId) = await SeedTripAsync(context);
        await context.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE logs
            ADD CONSTRAINT ck_test_activity_log_atomicity
            CHECK (
                action_type <> 'ActivityAdded'
                OR action_message <> 'Добавление активности «ACTIVITY-ROLLBACK-TEST»'
            ) NOT VALID
            """);
        var repository = new ActivityRepository(context, new TripRepository(context));
        var rejectedFlight = Flight with { Title = "ACTIVITY-ROLLBACK-TEST" };

        var exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => repository.CreateAsync(userId, tripId, rejectedFlight, CancellationToken.None));

        var postgresException = Assert.IsType<PostgresException>(exception.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, postgresException.SqlState);
        Assert.Equal("ck_test_activity_log_atomicity", postgresException.ConstraintName);
        Assert.False(await context.TripActivities.AnyAsync(activity => activity.TripId == tripId));
        Assert.False(await context.Logs.AnyAsync(log => log.TripId == tripId));

        var activityId = await repository.CreateAsync(userId, tripId, Flight, CancellationToken.None);

        var activity = Assert.Single(await repository.ListAsync(tripId, CancellationToken.None));
        Assert.Equal(activityId, activity.ActivityId);
        Assert.Equal(Flight.Title, activity.Title);
        Assert.Equal(1, await context.Logs.CountAsync(log => log.TripId == tripId));
    }

    [Fact]
    public void AddPersistence_RegistersScopedActivityRepository()
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=GroupTravels_Test"
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var provider = new ServiceCollection()
            .AddPersistence(configuration)
            .BuildServiceProvider(validateScopes: true);
        using var firstScope = provider.CreateScope();
        using var secondScope = provider.CreateScope();

        var repository = firstScope.ServiceProvider.GetRequiredService<IActivityRepository>();

        Assert.IsType<ActivityRepository>(repository);
        Assert.Same(repository, firstScope.ServiceProvider.GetRequiredService<IActivityRepository>());
        Assert.NotSame(repository, secondScope.ServiceProvider.GetRequiredService<IActivityRepository>());
    }

    private static AppDbContext CreateContext()
    {
        var configuration = new ConfigurationBuilder().AddUserSecrets<ActivityRepositoryTests>().Build();
        var connectionString = configuration.GetConnectionString("TestConnection")
            ?? throw new InvalidOperationException("Не настроено тестовое подключение TestConnection.");
        var connectionBuilder = new NpgsqlConnectionStringBuilder(connectionString);
        if (connectionBuilder.Database != "GroupTravels_Test")
            throw new InvalidOperationException("Тесты разрешены только для GroupTravels_Test.");

        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
        return new AppDbContext(options);
    }

    private static async Task<(int TripId, int UserId)> SeedTripAsync(
        AppDbContext context, string? membershipStatus = "Accepted")
    {
        var user = new User
        {
            Name = "Участник поездки",
            Phone = $"+7980{Random.Shared.Next(1_000_000, 10_000_000)}"
        };
        var trip = new Trip
        {
            Name = "Поездка с активностями",
            StartDate = new DateOnly(2026, 12, 15),
            EndDate = new DateOnly(2026, 12, 18)
        };
        context.AddRange(user, trip);
        if (membershipStatus is not null)
        {
            context.TripMembers.Add(new TripMember
            {
                User = user,
                Trip = trip,
                Role = "Member",
                Status = membershipStatus
            });
        }

        await context.SaveChangesAsync();
        return (trip.Id, user.Id);
    }
}
