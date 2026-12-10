using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Extensions;
using TripService.Application.Logs;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/trips/{tripId:int}/logs")]
public sealed class LogsController : ControllerBase
{
    private readonly TripLogService _logService;

    public LogsController(TripLogService logService)
    {
        _logService = logService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        int tripId,
        CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId))
        {
            return Unauthorized();
        }

        var logs = await _logService.GetLogsAsync(
            userId,
            tripId,
            ct);

        if (logs is null)
        {
            return NotFound();
        }

        return Ok(new { logs });
    }
}