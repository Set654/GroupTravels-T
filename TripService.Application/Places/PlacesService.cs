using TripService.Application.Trips;

namespace TripService.Application.Places;

public sealed class PlacesService(ITripRepository trips, Func<IPlacesClient> clientFactory)
{
    public Task<PlaceCategoriesResponse?> GetCategoriesAsync(int userId, int tripId, CancellationToken ct) =>
        WithAccessAsync(userId, tripId, () => Client().GetCategoriesAsync(ct), ct);

    public Task<PlaceCitiesResponse?> FindCitiesAsync(int userId, int tripId, string? query,
        string? countryCode, CancellationToken ct) =>
        WithAccessAsync(userId, tripId, () =>
        {
            var name = ValidateCity(query);
            var country = NormalizeCountry(countryCode);
            return Client().FindCitiesAsync(name, country, ct);
        }, ct);

    public Task<PlaceSearchResponse?> SearchAsync(int userId, int tripId, string? city,
        string? countryCode, string? cityId, string? category, int? limit, string? sort, CancellationToken ct) =>
        WithAccessAsync(userId, tripId, () =>
        {
            var name = ValidateCity(city);
            var country = NormalizeCountry(countryCode);
            category ??= "sights";
            sort ??= "distance";
            int count = limit ?? 20;
            if (category is not ("sights" or "museums" or "parks" or "culture" or "entertainment") ||
                sort is not ("distance" or "name" or "provider") || count is < 1 or > 20 ||
                (cityId is not null && (string.IsNullOrWhiteSpace(cityId) || cityId.Length is < 2 or > 2048 ||
                    !cityId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '~' or '-'))))
                throw InvalidParameters();

            return Client().SearchAsync(new PlacesSearchQuery(name, country, cityId, category, count, sort), ct);
        }, ct);

    public Task<PlaceImportResponse?> ImportAsync(int userId, int tripId, string? sourceUrl, CancellationToken ct) =>
        WithAccessAsync(userId, tripId, () =>
        {
            if (string.IsNullOrWhiteSpace(sourceUrl) || sourceUrl.Length > 2048)
                throw InvalidParameters();
            // The internal service validates the Wikipedia allowlist and never opens a user-supplied URL.
            return Client().ImportAsync(sourceUrl, ct);
        }, ct);

    private async Task<T?> WithAccessAsync<T>(int userId, int tripId, Func<Task<T>> operation,
        CancellationToken ct) where T : class
    {
        if (await trips.GetAccessAsync(userId, tripId, ct) is null)
            return null;
        return await operation();
    }

    private IPlacesClient Client()
    {
        try { return clientFactory(); }
        catch (InvalidOperationException ex)
        {
            throw new PlacesServiceException(503, "PLACE_SERVICE_UNAVAILABLE",
                "Сервис мест временно недоступен.", ex);
        }
    }

    private static string ValidateCity(string? value)
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200 || name.Any(char.IsControl))
            throw InvalidParameters();
        return name;
    }

    private static string? NormalizeCountry(string? value)
    {
        if (value is null) return null;
        if (value.Length != 2 || !value.All(char.IsAsciiLetter))
            throw InvalidParameters();
        return value.ToLowerInvariant();
    }

    private static PlacesServiceException InvalidParameters() =>
        new(400, "INVALID_PLACE_PARAMETERS", "Проверьте параметры запроса.");
}
