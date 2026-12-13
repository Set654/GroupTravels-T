using TripService.Domain.Entities;

namespace TripService.Application.Activities;

public sealed record CreateActivityCommand(
    string? Title,
    string? Type,
    string? Description,
    string? Location,
    string? SourceUrl,
    DateTime? ScheduledAt,
    IReadOnlyList<ActivityAttributionInput?>? Attributions = null);

public sealed record ActivityAttributionInput(string? Name, string? Url);

public sealed record ActivityInfo(
    int ActivityId,
    int TripId,
    string Title,
    string Type,
    string? Description,
    string Location,
    string? SourceUrl,
    DateTime? ScheduledAt)
{
    public IReadOnlyList<ActivityAttribution> Attributions { get; init; } = [];
}

public interface IActivityRepository
{
    Task<int> CreateAsync(
        int userId,
        int tripId,
        CreateActivityCommand command,
        CancellationToken ct);

    Task<IReadOnlyList<ActivityInfo>> ListAsync(
        int tripId,
        CancellationToken ct);
}