using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Extensions;
using TripService.Application.Flights;
using TripService.Infrastructure.Flights;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/trips/{tripId:int}/flights")]
public sealed class FlightsController : ControllerBase
{
    private readonly FlightSearchService _service;

    public FlightsController(FlightSearchService service) => _service = service;

    [HttpGet("search")]
    public async Task<IActionResult> Search(int tripId, [FromQuery] string? origin,
        [FromQuery] string? destination, [FromQuery] string? departureDate,
        CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        try
        {
            var result = await _service.SearchAsync(userId, tripId, origin, destination, departureDate, ct);
            if (result is null)
                return Problem(statusCode: 404, title: "Поездка не найдена.",
                    extensions: new Dictionary<string, object?> { ["code"] = "TRIP_NOT_FOUND" });

            return Ok(new { tripId, result.Source, result.DataType, result.Currency, result.Flights });
        }
        catch (FlightSearchException ex)
        {
            return Problem(statusCode: ex.StatusCode, title: ex.Message,
                extensions: new Dictionary<string, object?> { ["code"] = ex.ErrorCode });
        }
        catch (ArgumentException ex)
        {
            return Problem(statusCode: 400, title: ex.Message,
                extensions: new Dictionary<string, object?> { ["code"] = "INVALID_SEARCH_PARAMETERS" });
        }
    }
}
