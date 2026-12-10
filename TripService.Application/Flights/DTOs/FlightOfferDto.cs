using System.Text.Json.Serialization;

namespace TripService.Application.Flights.DTOs;

public sealed class FlightOfferDto
{
    public required string Origin { get; init; }

    public required string Destination { get; init; }

    [JsonRequired]
    public DateOnly DepartureDate { get; init; }

    [JsonRequired]
    public DateTimeOffset? DepartureAt { get; init; }

    [JsonRequired]
    public string? Airline { get; init; }

    [JsonRequired]
    public string? FlightNumber { get; init; }

    [JsonRequired]
    public decimal Price { get; init; }

    [JsonRequired]
    public string Currency { get; init; } = "RUB";

    [JsonRequired]
    public int? Transfers { get; init; }

    [JsonRequired]
    public int? DurationMinutes { get; init; }

    [JsonRequired]
    public string? BookingUrl { get; init; }
}