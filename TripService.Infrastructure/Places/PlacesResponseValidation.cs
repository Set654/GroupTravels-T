using System.Diagnostics.CodeAnalysis;
using System.Text;
using TripService.Application.Places;

namespace TripService.Infrastructure.Places;

internal static class PlacesResponseValidation
{
    private static readonly HashSet<string> WikipediaHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "ru.wikipedia.org", "en.wikipedia.org", "be.wikipedia.org", "de.wikipedia.org", "fr.wikipedia.org",
        "es.wikipedia.org", "it.wikipedia.org", "pl.wikipedia.org", "uk.wikipedia.org", "pt.wikipedia.org"
    };

    internal static bool IsValid(PlaceCategoriesResponse response) =>
        response.Categories.All(category => category is not null &&
            category.Code is "sights" or "museums" or "parks" or "culture" or "entertainment" &&
            !string.IsNullOrWhiteSpace(category.Name));

    internal static bool IsValid(PlaceCitiesResponse response) =>
        response.Source == "Geoapify" && response.Cities.Count <= 10 &&
        response.Cities.All(IsValidCity) && ValidAttributions(response.Attributions);

    internal static bool IsValid(PlaceSearchResponse response) =>
        response.Source == "Geoapify" && IsValidCity(response.City) && response.Places.Count <= 20 &&
        response.Places.All(place => ValidPlace(place) && place.Source == "Geoapify" && place.SourceUrl is null) &&
        ValidAttributions(response.Attributions);

    internal static bool IsValid(PlaceImportResponse response) =>
        ValidPlace(response.Place) && response.Place.Source == "Wikipedia" &&
        TryGetHttpsUri(response.Place.SourceUrl, out var uri) && WikipediaHosts.Contains(uri.IdnHost) &&
        uri.AbsolutePath.StartsWith("/wiki/", StringComparison.Ordinal) && uri.AbsolutePath.Length > "/wiki/".Length &&
        uri.Query.Length == 0 && uri.Fragment.Length == 0 && ValidAttributions(response.Attributions);

    internal static bool IsValidCity(PlaceCity? city) =>
        city is not null && city.SourceId.Length is >= 2 and <= 2048 &&
        city.SourceId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '~' or '-') &&
        !string.IsNullOrWhiteSpace(city.Name) && !string.IsNullOrWhiteSpace(city.DisplayName) &&
        city.CountryCode.Length == 2 && city.CountryCode.All(c => c is >= 'a' and <= 'z') &&
        ValidCoordinates(city.Latitude, city.Longitude) && city.Confidence is null or >= 0 and <= 1;

    private static bool ValidPlace([NotNullWhen(true)] PlaceDetails? place) =>
        place is not null && ValidCoordinates(place.Latitude, place.Longitude) &&
        place.Categories.All(category => category is not null) &&
        (place.DistanceMeters is null || double.IsFinite(place.DistanceMeters.Value) && place.DistanceMeters >= 0) &&
        (place.Description is null || place.Description.EnumerateRunes().Count() <= 500);

    private static bool ValidCoordinates(double latitude, double longitude) =>
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;

    private static bool ValidAttributions(IReadOnlyList<PlaceAttribution> attributions) =>
        attributions.All(attribution => attribution is not null && !string.IsNullOrWhiteSpace(attribution.Name) &&
            TryGetHttpsUri(attribution.Url, out _));

    private static bool TryGetHttpsUri(string? value, [NotNullWhen(true)] out Uri? uri) =>
        Uri.TryCreate(value, UriKind.Absolute, out uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
        !string.IsNullOrEmpty(uri.Host) && uri.UserInfo.Length == 0 &&
        !string.IsNullOrEmpty(value) && !value.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c == '\\');
}
