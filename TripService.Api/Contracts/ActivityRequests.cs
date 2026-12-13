using TripService.Application.Activities;

namespace TripService.Api.Contracts;

public sealed class CreateActivityRequest
{
    public string? Title { get; set; }
    public string? Type { get; set; }
    public string? Description { get; set; }
    public string? Location { get; set; }
    public string? SourceUrl { get; set; }
    public string? ScheduledAt { get; set; }
    public IReadOnlyList<ActivityAttributionInput?>? Attributions { get; set; }
}