using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Extensions;
using TripService.Application.Expenses;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/trips/{tripId:int}/balances")]
public sealed class BalancesController : ControllerBase
{
    private readonly BalanceService _service;
    public BalancesController(BalanceService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> Get(int tripId, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        var result = await _service.GetAsync(userId, tripId, ct);
        if (result is null)
            return Problem(statusCode: 404, title: "Поездка не найдена.",
                extensions: new Dictionary<string, object?> { ["code"] = "TRIP_NOT_FOUND" });
        return Ok(result);
    }
}
