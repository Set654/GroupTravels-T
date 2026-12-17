using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TripService.Infrastructure.Authentication;
using TripService.Infrastructure.Persistence;

namespace TripService.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/auth/demo")]
public sealed class DemoController(
    IWebHostEnvironment environment, IConfiguration configuration, AppDbContext db, JwtTokenService tokens)
    : ControllerBase
{
    private bool IsEnabled => environment.IsDevelopment()
        && configuration.GetValue<bool>("Demo:Enabled")
        && db.Database.GetDbConnection().Database == "GroupTravels_Demo";

    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public IActionResult Status() => Ok(new { enabled = IsEnabled });

    [HttpPost]
    [Consumes("application/json")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    public async Task<IActionResult> SignIn(CancellationToken ct)
    {
        if (!IsEnabled)
            return NotFound();
        if (!Request.HasJsonContentType())
            return StatusCode(StatusCodes.Status415UnsupportedMediaType);

        var userId = await DemoData.CreateAsync(db, ct);
        return Ok(new { token = tokens.GenerateToken(userId), userId });
    }
}
