namespace TripService.Infrastructure.Configuration;

public sealed class SmsRuOptions
{
    public const string SectionName = "SmsRu";

    public string? ApiId { get; set; }
    public string? Sender { get; set; }
    public bool TestMode { get; set; } = true;
}
