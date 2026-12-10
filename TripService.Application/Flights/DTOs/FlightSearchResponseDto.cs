using System.Text.Json.Serialization;

namespace TripService.Application.Flights.DTOs;

public sealed class FlightSearchResponseDto
{
    [JsonRequired]
    public string Source { get; init; } = "Aviasales";

    [JsonRequired]
    public string DataType { get; init; } = "cached_offers";

    [JsonRequired]
    public string Currency { get; init; } = "RUB";

    [JsonRequired]
    public List<FlightOfferDto> Flights { get; init; } = new();
}