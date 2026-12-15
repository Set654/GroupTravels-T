namespace TripService.Infrastructure.Configuration;

public sealed class PythonOcrOptions
{
    public const string SectionName = "PythonOcr";
    public string BaseUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 60;
}
