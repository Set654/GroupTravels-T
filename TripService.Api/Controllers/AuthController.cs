using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Contracts;
using TripService.Application.Auth;
using TripService.Infrastructure.Authentication;

namespace TripService.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/auth/phone")]
public sealed class AuthController : ControllerBase
{
    private readonly AuthService _auth;
    private readonly JwtTokenService _tokens;

    public AuthController(AuthService auth, JwtTokenService tokens)
    {
        _auth = auth;
        _tokens = tokens;
    }

    [HttpPost("send-code")]
    public async Task<IActionResult> SendCode(SendCodeRequest request, CancellationToken ct)
    {
        try
        {
            var ip = HttpContext.Connection.RemoteIpAddress;
            if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
            await _auth.SendCodeAsync(request.Phone, ip?.ToString() ?? "unknown", ct);
            return Ok(new { status = "Sent" });
        }
        catch (AuthFailure ex) { return AuthProblem(ex); }
    }

    [HttpPost("verify-code")]
    public async Task<IActionResult> VerifyCode(VerifyCodeRequest request, CancellationToken ct)
    {
        try
        {
            var user = await _auth.VerifyCodeAsync(request.Phone, request.Code, ct);
            return Ok(new { token = _tokens.GenerateToken(user.UserId), user.UserId, user.IsNewUser });
        }
        catch (AuthFailure ex) { return AuthProblem(ex); }
    }

    private IActionResult AuthProblem(AuthFailure ex)
    {
        if (ex.RetryAfter is TimeSpan delay)
            Response.Headers["Retry-After"] = Math.Max(1, Math.Ceiling(delay.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        return Problem(statusCode: ex.StatusCode, title: ex.Message,
            extensions: new Dictionary<string, object?> { ["code"] = ex.Code });
    }
}
