using Microsoft.EntityFrameworkCore;
using TripService.Application.Activities;
using TripService.Application.Trips;
using TripService.Domain.Entities;
using TripService.Infrastructure.Persistence;

namespace TripService.Infrastructure.Repositories;

public sealed class ActivityRepository : IActivityRepository
{
    private readonly AppDbContext _context;
    private readonly ITripRepository _trips;

    public ActivityRepository(AppDbContext context, ITripRepository trips)
    {
        _context = context;
        _trips = trips;
    }

    public async Task<int> CreateAsync(
        int userId,
        int tripId,
        CreateActivityCommand command,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);

        if (await _trips.GetAccessAsync(userId, tripId, ct) is null)
            throw new UnauthorizedAccessException("Поездка недоступна пользователю.");

        if (string.IsNullOrWhiteSpace(command.Title) || command.Title.Length > 100 ||
            string.IsNullOrWhiteSpace(command.Type) || command.Type.Length > 30 ||
            string.IsNullOrWhiteSpace(command.Location) || command.Location.Length > 255 ||
            command.Description?.Length > 500)
        {
            throw new ArgumentException("Некорректные данные активности.", nameof(command));
        }

        if (command.ScheduledAt is DateTime scheduledAt && scheduledAt.Kind != DateTimeKind.Utc)
            throw new ArgumentException("Время активности должно быть в UTC.", nameof(command));

        var activity = new TripActivity
        {
            TripId = tripId,
            Title = command.Title,
            Type = command.Type,
            Description = command.Description,
            Location = command.Location,
            SourceUrl = command.SourceUrl,
            ScheduledAt = command.ScheduledAt,
            Attributions = ActivityAttributionValidator.Normalize(command.Attributions)
        };

        var log = new Log
        {
            TripId = tripId,
            UserId = userId,
            ActionType = "ActivityAdded",
            ActionMessage = $"Добавление активности «{activity.Title}»",
            Timestamp = DateTime.UtcNow
        };

        _context.TripActivities.Add(activity);
        _context.Logs.Add(log);

        try
        {
            await _context.SaveChangesAsync(ct);
        }
        catch
        {
            _context.Entry(activity).State = EntityState.Detached;
            _context.Entry(log).State = EntityState.Detached;
            throw;
        }

        return activity.Id;
    }

    public async Task<IReadOnlyList<ActivityInfo>> ListAsync(int tripId, CancellationToken ct)
    {
        return await _context.TripActivities
            .AsNoTracking()
            .Where(activity => activity.TripId == tripId)
            .OrderBy(activity => activity.ScheduledAt == null)
            .ThenBy(activity => activity.ScheduledAt)
            .ThenBy(activity => activity.Id)
            .Select(activity => new ActivityInfo(
                activity.Id,
                activity.TripId,
                activity.Title,
                activity.Type,
                activity.Description,
                activity.Location,
                activity.SourceUrl,
                activity.ScheduledAt)
            {
                Attributions = activity.Attributions
            })
            .ToListAsync(ct);
    }
}
