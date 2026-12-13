using TripService.Application.Flights;
using TripService.Application.Trips;

namespace TripService.Application.Activities;

public sealed class ActivityValidationException : ArgumentException
{
    public string Code { get; }
    public ActivityValidationException(string code, string message) : base(message) => Code = code;
}

public sealed class ActivityService
{
    private readonly IActivityRepository _activities;
    private readonly ITripRepository _trips;

    public ActivityService(IActivityRepository activities, ITripRepository trips)
    {
        _activities = activities;
        _trips = trips;
    }

    public async Task<IReadOnlyList<ActivityInfo>?> ListAsync(int userId, int tripId, CancellationToken ct)
    {
        if (await _trips.GetAccessAsync(userId, tripId, ct) is null) return null;
        return await _activities.ListAsync(tripId, ct);
    }

    public async Task<int?> CreateAsync(int userId, int tripId, CreateActivityCommand command, CancellationToken ct)
    {
        if (await _trips.GetAccessAsync(userId, tripId, ct) is null) return null;
        var validated = Validate(command);
        return await _activities.CreateAsync(userId, tripId, validated, ct);
    }

    private static CreateActivityCommand Validate(CreateActivityCommand command)
    {
        var title = command.Title?.Trim();
        var type = command.Type?.Trim();
        var location = command.Location?.Trim();
        var description = command.Description?.Trim();
        var url = command.SourceUrl;

        if (string.IsNullOrWhiteSpace(title) || title.Length > 100 ||
            string.IsNullOrWhiteSpace(location) || location.Length > 255 ||
            description?.Length > 500 ||
            type is not ("Flight" or "Hotel" or "Sight" or "Event" or "Other"))
        {
            throw new ActivityValidationException("INVALID_ACTIVITY_DATA", "Проверьте название, тип, описание и место активности.");
        }

        if (command.ScheduledAt is DateTime scheduledAt && scheduledAt.Kind != DateTimeKind.Utc)
            throw new ActivityValidationException("INVALID_ACTIVITY_DATA", "Укажите дату и время в UTC с суффиксом Z либо null.");

        if (url is not null)
        {
            bool valid = type == "Flight" ? FlightBookingUrlValidator.IsValid(url) : IsSafeHttpsUrl(url);
            if (!valid)
                throw new ActivityValidationException("INVALID_SOURCE_URL", "Некорректная или недопустимая ссылка.");
        }

        return command with
        {
            Title = title,
            Type = type,
            Description = string.IsNullOrWhiteSpace(description) ? null : description,
            Location = location
        };
    }

    // Manual links are stored only, never fetched by this service.
    internal static bool IsSafeHttpsUrl(string url) =>
        url.Length is > 0 and <= 16384 &&
        !url.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\') &&
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        !string.IsNullOrEmpty(uri.Host) && string.IsNullOrEmpty(uri.UserInfo);
}
