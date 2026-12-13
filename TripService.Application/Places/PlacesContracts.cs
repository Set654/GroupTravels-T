namespace TripService.Application.Places;

public sealed record PlacesSearchQuery(
    string City,
    string? CountryCode = null,
    string? CityId = null,
    string Category = "sights",
    int Limit = 20,
    string Sort = "distance");

public sealed record PlaceCategory(string Code, string Name);

public sealed record PlaceCity(
    string SourceId,
    string Name,
    string? Country,
    string CountryCode,
    string? State,
    string DisplayName,
    double Latitude,
    double Longitude,
    double? Confidence);

public sealed record PlaceAttribution(string Name, string Url);

public sealed record PlaceDetails(
    string Source,
    string? SourceId,
    string? Name,
    string? Address,
    double Latitude,
    double Longitude,
    IReadOnlyList<string> Categories,
    double? DistanceMeters,
    string? Description,
    string? SourceUrl);

public sealed record PlaceCategoriesResponse(IReadOnlyList<PlaceCategory> Categories);

public sealed record PlaceCitiesResponse(
    string Source,
    IReadOnlyList<PlaceCity> Cities,
    IReadOnlyList<PlaceAttribution> Attributions);

public sealed record PlaceSearchResponse(
    string Source,
    PlaceCity City,
    IReadOnlyList<PlaceDetails> Places,
    IReadOnlyList<PlaceAttribution> Attributions);

public sealed record PlaceImportResponse(
    PlaceDetails Place,
    IReadOnlyList<PlaceAttribution> Attributions);

public interface IPlacesClient
{
    Task<PlaceCategoriesResponse> GetCategoriesAsync(CancellationToken ct = default);
    Task<PlaceCitiesResponse> FindCitiesAsync(string query, string? countryCode = null, CancellationToken ct = default);
    Task<PlaceSearchResponse> SearchAsync(PlacesSearchQuery query, CancellationToken ct = default);
    Task<PlaceImportResponse> ImportAsync(string sourceUrl, CancellationToken ct = default);
}
