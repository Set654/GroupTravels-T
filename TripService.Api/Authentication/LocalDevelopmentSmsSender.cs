using System.Net;
using TripService.Application.Auth.Interfaces;

namespace TripService.Api.Authentication;

// Explicit opt-in local testing only. Never returns an OTP in HTTP or enables it in production.
public sealed class LocalDevelopmentSmsSender : ISmsSender
{
    private readonly IWebHostEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly IHttpContextAccessor _context;

    public LocalDevelopmentSmsSender(IWebHostEnvironment environment,
        IConfiguration configuration, IHttpContextAccessor context)
    {
        _environment = environment;
        _configuration = configuration;
        _context = context;
    }

    public bool IsAvailable
    {
        get
        {
            var ip = _context.HttpContext?.Connection.RemoteIpAddress;
            if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
            return _environment.IsDevelopment() &&
                _configuration.GetValue<bool>("Otp:EnableLocalConsoleDelivery") &&
                ip is not null && IPAddress.IsLoopback(ip);
        }
    }

    public Task<bool> SendAsync(string phone, string code, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsAvailable) return Task.FromResult(false);
        Console.WriteLine($"[LOCAL DEV OTP] {code}");
        return Task.FromResult(true);
    }
}
