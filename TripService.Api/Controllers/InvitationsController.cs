using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Contracts;
using TripService.Api.Extensions;
using TripService.Application.Trips;

namespace TripService.Api.Controllers;

[ApiController]
[Route("api/trips")]
[Authorize]
public sealed class InvitationsController : ControllerBase
{
    private readonly TripMemberService _memberService;

    public InvitationsController(
        TripMemberService memberService)
    {
        _memberService = memberService;
    }

    [HttpPost("{tripId:int}/invite")]
    public async Task<IActionResult> Invite(
        int tripId,
        [FromBody] InviteMemberRequest request,
        CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId))
        {
            return Unauthorized();
        }

        try
        {
            var result = await _memberService.InviteAsync(
                userId,
                tripId,
                request.Email,
                request.Phone,
                ct);

            switch (result.Status)
            {
                case InviteStatus.Created:
                    return StatusCode(
                        StatusCodes.Status201Created,
                        new
                        {
                            memberId = result.MemberId,
                            status = "Pending"
                        });

                case InviteStatus.UserNotFound:
                    return Problem(statusCode: 404,
                        title: "Пользователь не зарегистрирован.",
                        extensions: new Dictionary<string, object?> { ["code"] = "INVITEE_NOT_FOUND" });

                case InviteStatus.AlreadyInvited:
                    return Problem(statusCode: 409,
                        title: "Пользователь уже состоит в поездке или был приглашён.",
                        extensions: new Dictionary<string, object?> { ["code"] = "INVITATION_CONFLICT" });

                case InviteStatus.TripNotFound:
                    return Problem(statusCode: 404,
                        title: "Поездка не найдена или недоступна.",
                        extensions: new Dictionary<string, object?> { ["code"] = "TRIP_NOT_FOUND" });

                case InviteStatus.Forbidden:
                    return Problem(statusCode: 403,
                        title: "Недостаточно прав для этого действия.",
                        extensions: new Dictionary<string, object?> { ["code"] = "FORBIDDEN" });

                default:
                    return StatusCode(
                        StatusCodes.Status500InternalServerError);
            }
        }
        catch (ArgumentException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: ex.Message,
                extensions: new Dictionary<string, object?> { ["code"] = "INVALID_INVITATION_DATA" });
        }
    }

    [HttpGet("invitations")]
    public async Task<IActionResult> GetInvitations(
        CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId))
        {
            return Unauthorized();
        }

        var invitations =
            await _memberService.GetInvitationsAsync(
                userId,
                ct);

        return Ok(new { invitations });
    }

    [HttpPut("{tripId:int}/invite/respond")]
    public async Task<IActionResult> Respond(
        int tripId,
        [FromBody] RespondInvitationRequest request,
        CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId))
        {
            return Unauthorized();
        }

        try
        {
            var result =
                await _memberService.RespondToInviteAsync(
                    userId,
                    tripId,
                    request.MemberId,
                    request.Decision,
                    ct);

            switch (result)
            {
                case RespondInvitationStatus.NotFound:
                    return Problem(statusCode: 404,
                        title: "Приглашение не найдено.",
                        extensions: new Dictionary<string, object?> { ["code"] = "INVITATION_NOT_FOUND" });
                case RespondInvitationStatus.Forbidden:
                    return Problem(statusCode: 403,
                        title: "Это приглашение предназначено другому пользователю.",
                        extensions: new Dictionary<string, object?> { ["code"] = "INVITATION_FORBIDDEN" });
                case RespondInvitationStatus.Conflict:
                    return Problem(statusCode: 409,
                        title: "Приглашение уже обработано.",
                        extensions: new Dictionary<string, object?> { ["code"] = "INVITATION_CONFLICT" });
                case RespondInvitationStatus.Success:
                    break;
                default:
                    throw new InvalidOperationException("Unknown invitation response status.");
            }

            return Ok(new
            {
                memberId = request.MemberId,
                status = request.Decision == "Accept"
                    ? "Accepted"
                    : "Declined"
            });
        }
        catch (ArgumentException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: ex.Message,
                extensions: new Dictionary<string, object?> { ["code"] = "INVALID_INVITATION_DATA" });
        }
    }
}