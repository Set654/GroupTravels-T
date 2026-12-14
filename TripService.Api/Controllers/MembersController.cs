using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Contracts;
using TripService.Api.Extensions;
using TripService.Application.Trips;

namespace TripService.Api.Controllers;

[ApiController]
[Route("api/trips/{tripId:int}/members")]
[Authorize]
public sealed class MembersController : ControllerBase
{
    private readonly TripMemberService _memberService;

    public MembersController(TripMemberService memberService)
    {
        _memberService = memberService;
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

        var members = await _memberService.GetMembersAsync(
            userId,
            tripId,
            ct);

        if (members is null)
        {
            return Problem(statusCode: 404,
                title: "Поездка не найдена или недоступна.",
                extensions: new Dictionary<string, object?> { ["code"] = "TRIP_NOT_FOUND" });
        }

        return Ok(new { members });
    }

    [HttpPost("virtual")]
    public async Task<IActionResult> AddVirtual(
        int tripId,
        [FromBody] AddVirtualMemberRequest request,
        CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await _memberService.AddVirtualAsync(
                userId,
                tripId,
                request.VirtualName,
                ct);

            if (result.Status == AddVirtualStatus.TripNotFound)
                return Problem(statusCode: 404,
                    title: "Поездка не найдена или недоступна.",
                    extensions: new Dictionary<string, object?> { ["code"] = "TRIP_NOT_FOUND" });
            if (result.Status == AddVirtualStatus.Forbidden)
                return Problem(statusCode: 403,
                    title: "Недостаточно прав для этого действия.",
                    extensions: new Dictionary<string, object?> { ["code"] = "FORBIDDEN" });

            var member = result.Member ?? throw new InvalidOperationException("Missing virtual member.");

            return StatusCode(
                StatusCodes.Status201Created,
                new
                {
                    memberId = member.MemberId,
                    virtualName = member.DisplayName,
                    role = member.Role,
                    status = member.Status
                });
        }
        catch (ArgumentException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: ex.Message,
                extensions: new Dictionary<string, object?> { ["code"] = "INVALID_MEMBER_DATA" });
        }
    }
}