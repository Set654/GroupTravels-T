using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using TripService.Api.Controllers;
using TripService.Api.Extensions;
using TripService.Infrastructure.Authentication;
using TripService.Infrastructure.Persistence;

namespace TripService.Api.Tests;

public sealed class DemoAuthApiTests
{
    private const string DemoPath = "/api/auth/demo";
    private const string DemoDatabase = "GroupTravels_Demo";
    private const string StandardDatabase = "GroupTravels";
    private const string StandardIssuer = "TTravel";
    private const string StandardAudience = "TTravelApi";
    private const string DemoIssuer = "TTravelDemo";
    private const string DemoAudience = "TTravelDemoApi";
    private const string ProtectedPath = "/protected";

    [Theory]
    [InlineData("Production", "true", DemoDatabase)]
    [InlineData("Development", "false", DemoDatabase)]
    [InlineData("Development", null, DemoDatabase)]
    [InlineData("Development", "true", StandardDatabase)]
    public async Task DemoWithoutAllRequiredSettings_IsUnavailable(
        string environment, string? enabled, string database)
    {
        await using var app = await StartApp(environment, enabled, database);
        using var client = app.GetTestClient();

        using var status = JsonDocument.Parse(await client.GetStringAsync(DemoPath));
        Assert.False(status.RootElement.GetProperty("enabled").GetBoolean());

        using var body = new StringContent("{}", Encoding.UTF8, "application/json");
        using var response = await client.PostAsync(DemoPath, body);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task EnabledDemo_RejectsPostWithoutJson()
    {
        await using var app = await StartApp(Environments.Development, "true", DemoDatabase);
        using var client = app.GetTestClient();

        using var status = JsonDocument.Parse(await client.GetStringAsync(DemoPath));
        Assert.True(status.RootElement.GetProperty("enabled").GetBoolean());

        using var response = await client.PostAsync(DemoPath, content: null);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Theory]
    [InlineData(DemoIssuer, DemoAudience)]
    [InlineData(StandardIssuer, DemoAudience)]
    [InlineData(DemoIssuer, StandardAudience)]
    public async Task StandardApi_RejectsTokenWithDemoIssuerOrAudience(string issuer, string audience)
    {
        await using var standard = await StartApp(Environments.Development, null, StandardDatabase);
        await using var other = await StartApp(Environments.Development, "true", DemoDatabase, issuer, audience);
        using var client = standard.GetTestClient();

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(standard));
        using var sameEnvironment = await client.GetAsync(ProtectedPath);
        Assert.Equal(HttpStatusCode.OK, sameEnvironment.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", IssueToken(other));
        using var crossEnvironment = await client.GetAsync(ProtectedPath);
        Assert.Equal(HttpStatusCode.Unauthorized, crossEnvironment.StatusCode);
    }

    private static string IssueToken(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<JwtTokenService>().GenerateToken(1);
    }

    private static async Task<WebApplication> StartApp(
        string environment, string? enabled, string database,
        string issuer = StandardIssuer, string audience = StandardAudience)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Demo:Enabled"] = enabled,
            ["Jwt:Issuer"] = issuer,
            ["Jwt:Audience"] = audience,
            ["Jwt:ExpirationMinutes"] = "60",
            ["Jwt:SigningKeyBase64"] = Convert.ToBase64String(new byte[32])
        });
        // Guard checks read the database name from this connection without opening it.
        builder.Services.AddDbContext<AppDbContext>(options =>
            options.UseNpgsql($"Host=127.0.0.1;Port=1;Database={database};Username=test;Timeout=1"));
        builder.Services.AddControllers().AddApplicationPart(typeof(DemoController).Assembly);
        builder.Services.AddJwtAuthentication(builder.Configuration);

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapGet(ProtectedPath, () => "OK").RequireAuthorization();
        await app.StartAsync();
        return app;
    }
}
