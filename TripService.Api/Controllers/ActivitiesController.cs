using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Contracts;
using TripService.Api.Extensions;
using TripService.Application.Activities;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/trips/{tripId:int}/activities")]
public sealed class ActivitiesController : ControllerBase
{
    private readonly ActivityService _service;
    public ActivitiesController(ActivityService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetAll(int tripId, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        var activities = await _service.ListAsync(userId, tripId, ct);
        if (activities is null) return TripNotFound();
        return Ok(new { activities });
    }

    [HttpPost]
    public async Task<IActionResult> Create(int tripId, CreateActivityRequest request, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        try
        {
            var command = new CreateActivityCommand(request.Title, request.Type, request.Description,
                request.Location, request.SourceUrl, request.ScheduledAt);
            var id = await _service.CreateAsync(userId, tripId, command, ct);
            if (id is null) return TripNotFound();
            return StatusCode(201, new { activityId = id.Value, tripId, type = request.Type!.Trim() });
        }
        catch (ActivityValidationException ex)
        {
            return Error(400, ex.Code, ex.Message);
        }
        catch (UnauthorizedAccessException)
        {
            return TripNotFound();
        }
        catch (ArgumentException)
        {
            return Error(400, "INVALID_ACTIVITY_DATA", "Проверьте данные активности.");
        }
    }

    private IActionResult TripNotFound() => Error(404, "TRIP_NOT_FOUND", "Поездка не найдена или недоступна.");
    private IActionResult Error(int status, string code, string title) => Problem(statusCode: status,
        title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
