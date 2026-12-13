using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TripService.Application.Places;
using TripService.Infrastructure.Configuration;

namespace TripService.Infrastructure.Places;

public sealed class PlacesClient : IPlacesClient
{
    private const string PathPrefix = "/internal/places";
    internal const string ApiKeyHeader = "X-Internal-Api-Key";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private readonly HttpClient _httpClient;
    private readonly string _apiKey;

    public PlacesClient(HttpClient httpClient, IOptions<PythonPlacesOptions> options)
    {
        _httpClient = httpClient;
        _apiKey = options.Value.ApiKey;
        if (_apiKey is null || _apiKey.Length is < 32 or > 256 || _apiKey.Any(c => c < '!' || c > '~'))
            throw new InvalidOperationException("Некорректный PythonPlaces:ApiKey.");
    }

    public Task<PlaceCategoriesResponse> GetCategoriesAsync(CancellationToken ct = default) =>
        SendAsync<PlaceCategoriesResponse>(HttpMethod.Get, PathPrefix + "/categories", PlacesResponseValidation.IsValid, ct);

    public Task<PlaceCitiesResponse> FindCitiesAsync(string query, string? countryCode = null, CancellationToken ct = default) =>
        SendAsync<PlaceCitiesResponse>(HttpMethod.Get,
            WithQuery("/cities", ("query", query), ("countryCode", countryCode)),
            PlacesResponseValidation.IsValid, ct);

    public Task<PlaceSearchResponse> SearchAsync(PlacesSearchQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);

        var path = WithQuery("/search",
            ("city", query.City), ("countryCode", query.CountryCode), ("cityId", query.CityId),
            ("category", query.Category), ("limit", query.Limit.ToString(CultureInfo.InvariantCulture)),
            ("sort", query.Sort));

        return SendAsync<PlaceSearchResponse>(HttpMethod.Get, path,
            response => PlacesResponseValidation.IsValid(response) && response.Places.Count <= query.Limit &&
                (query.CityId is null || response.City.SourceId == query.CityId), ct);
    }

    public Task<PlaceImportResponse> ImportAsync(string sourceUrl, CancellationToken ct = default) =>
        SendAsync<PlaceImportResponse>(HttpMethod.Post, PathPrefix + "/import", PlacesResponseValidation.IsValid, ct,
            JsonContent.Create(new { sourceUrl }));

    private async Task<T> SendAsync<T>(
        HttpMethod method, string path, Func<T, bool> isValid, CancellationToken ct, HttpContent? content = null)
        where T : class
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add(ApiKeyHeader, _apiKey);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(_httpClient.Timeout);

        try
        {
            HttpResponseMessage response;
            try
            {
                response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, budget.Token);
            }
            catch (HttpRequestException ex)
            {
                throw new PlacesServiceException(503, "PLACE_SERVICE_UNAVAILABLE",
                    "Не удалось подключиться к сервису мест.", ex);
            }

            using (response)
            {
                if (response.StatusCode != HttpStatusCode.OK)
                    throw await ReadErrorAsync(response, budget.Token);

                var payload = await response.Content.ReadFromJsonAsync<T>(JsonOptions, budget.Token);
                return payload is not null && isValid(payload) ? payload : throw InvalidResponse();
            }
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new PlacesServiceException(504, "PLACE_REQUEST_TIMEOUT", "Сервис мест не ответил вовремя.", ex);
        }
        catch (Exception ex) when (ex is JsonException or IOException or HttpRequestException)
        {
            throw InvalidResponse(ex);
        }
    }

    private static async Task<PlacesServiceException> ReadErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        switch (status)
        {
            case 401:
                return new(502, "PLACES_INTEGRATION_AUTH_ERROR", "Ошибка авторизации сервиса мест.");
            case 503:
                return new(503, "PLACE_SERVICE_UNAVAILABLE", "Сервис мест временно недоступен.");
            case 504:
                return new(504, "PLACE_REQUEST_TIMEOUT", "Источник мест не ответил вовремя.");
        }

        if (status is not (400 or 404 or 409 or 413 or 415 or 422))
            return new(502, "PLACE_PROVIDER_ERROR", "Сервис мест не смог обработать запрос.");

        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(JsonOptions, ct);
        if (error is null)
            return InvalidResponse();

        var code = error.Code;
        return (status, code) switch
        {
            (400, "INVALID_PLACE_PARAMETERS") => new(status, code, "Проверьте параметры запроса."),
            (404, "CITY_NOT_FOUND") => new(status, code, "Город не найден."),
            (404, "PLACE_NOT_FOUND") => new(status, code, "Место не найдено."),
            (409, "CITY_SELECTION_REQUIRED") when error.Candidates.Count is > 0 and <= 10 &&
                error.Candidates.All(PlacesResponseValidation.IsValidCity) =>
                new(status, code, "Выберите город.", candidates: error.Candidates),
            (413, "REQUEST_TOO_LARGE") => new(status, code, "Запрос слишком большой."),
            (415, "UNSUPPORTED_MEDIA_TYPE") => new(status, code, "Формат запроса не поддерживается."),
            (422, "UNSUPPORTED_PLACE_URL") => new(status, code, "Ссылка не поддерживается."),
            (422, "PLACE_NOT_IMPORTABLE") => new(status, code, "Не удалось импортировать место по этой ссылке."),
            _ => InvalidResponse()
        };
    }

    private static PlacesServiceException InvalidResponse(Exception? innerException = null) =>
        new(502, "INVALID_PLACES_SERVICE_RESPONSE", "Сервис мест вернул некорректный ответ.", innerException);

    private static string WithQuery(string path, params (string Name, string? Value)[] parameters)
    {
        var pairs = parameters
            .Where(parameter => parameter.Value is not null)
            .Select(parameter => $"{parameter.Name}={Uri.EscapeDataString(parameter.Value!)}");

        return PathPrefix + path + "?" + string.Join("&", pairs);
    }

    private sealed record ErrorResponse(string Code, string Message, IReadOnlyList<PlaceCity> Candidates);
}
