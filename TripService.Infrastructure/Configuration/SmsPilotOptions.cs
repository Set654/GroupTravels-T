namespace TripService.Infrastructure.Configuration;

public sealed class SmsPilotOptions
{
    public const string SectionName = "SmsPilot";

    public string? ApiKey { get; set; }
    public string? Sender { get; set; }
    public bool TestMode { get; set; } = true;
}
