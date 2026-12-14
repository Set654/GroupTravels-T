using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Contracts;
using TripService.Api.Extensions;
using TripService.Application.Places;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/trips/{tripId:int}/places")]
public sealed class PlacesController(PlacesService service) : ControllerBase
{
    [HttpGet("categories")]
    public Task<IActionResult> Categories(int tripId, CancellationToken ct) =>
        ExecuteAsync(userId => service.GetCategoriesAsync(userId, tripId, ct), []);

    [HttpGet("cities")]
    public Task<IActionResult> Cities(int tripId, [FromQuery] string? query,
        [FromQuery] string? countryCode, CancellationToken ct) =>
        ExecuteAsync(userId => service.FindCitiesAsync(userId, tripId, query,
            Request.Query.ContainsKey("countryCode") ? countryCode ?? string.Empty : null, ct),
            ["query", "countryCode"]);

    [HttpGet("search")]
    public Task<IActionResult> Search(int tripId, [FromQuery] string? city,
        [FromQuery] string? countryCode, [FromQuery] string? cityId, [FromQuery] string? category,
        [FromQuery] string? limit, [FromQuery] string? sort, CancellationToken ct) =>
        ExecuteAsync(userId =>
        {
            int? count = null;
            if (Request.Query.ContainsKey("limit"))
            {
                if (!int.TryParse(limit, System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out int parsed))
                    throw new PlacesServiceException(400, "INVALID_PLACE_PARAMETERS", "Проверьте limit.");
                count = parsed;
            }
            // MVC maps empty query strings to null; retain explicit empty values for validation.
            string? QueryValue(string key, string? bound) =>
                Request.Query.ContainsKey(key) ? bound ?? string.Empty : null;
            return service.SearchAsync(userId, tripId, city, QueryValue("countryCode", countryCode),
                QueryValue("cityId", cityId), QueryValue("category", category), count, QueryValue("sort", sort), ct);
        }, ["city", "countryCode", "cityId", "category", "limit", "sort"]);

    [HttpPost("import")]
    public Task<IActionResult> Import(int tripId, [FromBody] ImportPlaceRequest request, CancellationToken ct) =>
        ExecuteAsync(userId => service.ImportAsync(userId, tripId, request.SourceUrl, ct), []);

    private async Task<IActionResult> ExecuteAsync<T>(Func<int, Task<T?>> operation,
        string[] allowedQueryKeys) where T : class
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        if (Request.Query.Any(pair => pair.Value.Count != 1 ||
                !allowedQueryKeys.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)))
            return Error(400, "INVALID_PLACE_PARAMETERS", "Проверьте параметры запроса.");
        try
        {
            var result = await operation(userId);
            if (result is null)
                return Error(404, "TRIP_NOT_FOUND", "Поездка не найдена.");
            Response.Headers.CacheControl = "no-store";
            return Ok(result);
        }
        catch (PlacesServiceException ex)
        {
            var extensions = new Dictionary<string, object?> { ["code"] = ex.ErrorCode };
            if (ex.StatusCode == 409 && ex.ErrorCode == "CITY_SELECTION_REQUIRED")
                extensions["candidates"] = ex.Candidates;
            Response.Headers.CacheControl = "no-store";
            return Problem(statusCode: ex.StatusCode, title: ex.Message, extensions: extensions);
        }
    }

    private IActionResult Error(int status, string code, string title)
    {
        Response.Headers.CacheControl = "no-store";
        return Problem(statusCode: status, title: title,
            extensions: new Dictionary<string, object?> { ["code"] = code });
    }
}
