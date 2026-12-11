namespace TripService.Infrastructure.Configuration;

public sealed class PythonPlacesOptions
{
    public const string SectionName = "PythonPlaces";

    public string BaseUrl { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 35;
}
