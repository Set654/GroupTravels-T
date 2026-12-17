using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Contracts;
using TripService.Api.Extensions;
using TripService.Application.Users;
using TripService.Application.Expenses;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/user")]
public sealed class UserController : ControllerBase
{
    private readonly UserService _users;
    private readonly BalanceService _balances;

    public UserController(UserService users, BalanceService balances)
    {
        _users = users;
        _balances = balances;
    }

    [HttpGet("profile")]
    public async Task<IActionResult> GetProfile(CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        var profile = await _users.GetAsync(userId, ct);
        return profile is null ? NotFound() : Ok(profile);
    }

    [HttpPut("profile")]
    public async Task<IActionResult> UpdateProfile(UpdateProfileRequest request, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        try
        {
            var result = await _users.UpdateAsync(userId, request.NameSpecified, request.Name, request.EmailSpecified,
                request.Email, request.PaymentUrlSpecified, request.TbankPaymentUrl,
                request.IsDarkTheme, ct);
            return result.Status switch
            {
                UpdateProfileStatus.Success => Ok(result.Profile),
                UpdateProfileStatus.UserNotFound => NotFound(),
                UpdateProfileStatus.EmailAlreadyExists => Problem(statusCode: 409,
                    title: "Этот email уже используется.",
                    extensions: new Dictionary<string, object?> { ["code"] = "EMAIL_ALREADY_USED" }),
                _ => throw new InvalidOperationException("Неизвестный результат обновления профиля.")
            };
        }
        catch (ArgumentException ex)
        {
            return Problem(statusCode: 400, title: ex.Message,
                extensions: new Dictionary<string, object?> { ["code"] = "INVALID_PROFILE_DATA" });
        }
    }

    [HttpGet("balance")]
    public async Task<IActionResult> GetBalance(CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        return Ok(await _balances.GetOverallAsync(userId, ct));
    }
}
