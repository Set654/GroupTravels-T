namespace TripService.Application.Places;

public sealed class PlacesServiceException(
    int statusCode,
    string errorCode,
    string message,
    Exception? innerException = null,
    IReadOnlyList<PlaceCity>? candidates = null) : Exception(message, innerException)
{
    public int StatusCode { get; } = statusCode;
    public string ErrorCode { get; } = errorCode;
    public IReadOnlyList<PlaceCity> Candidates { get; } = candidates ?? Array.Empty<PlaceCity>();
}
