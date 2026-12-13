using TripService.Domain.Entities;

namespace TripService.Application.Activities;

public static class ActivityAttributionValidator
{
    private const int MaxAttributions = 10;
    private const int MaxNameLength = 200;

    public static List<ActivityAttribution> Normalize(IReadOnlyList<ActivityAttributionInput?>? input)
    {
        if (input is null)
            return [];

        if (input.Count > MaxAttributions)
            throw InvalidAttributions();

        var attributions = new List<ActivityAttribution>(input.Count);
        foreach (var item in input)
        {
            var name = item?.Name?.Trim();
            var url = item?.Url;
            if (string.IsNullOrWhiteSpace(name) || name.Length > MaxNameLength ||
                url is null || !ActivityService.IsSafeHttpsUrl(url))
            {
                throw InvalidAttributions();
            }

            attributions.Add(new ActivityAttribution(name, url));
        }

        return attributions;
    }

    private static ActivityValidationException InvalidAttributions() =>
        new("INVALID_ACTIVITY_ATTRIBUTIONS",
            "Укажите до 10 источников с непустым названием до 200 символов и корректной HTTPS-ссылкой.");
}
