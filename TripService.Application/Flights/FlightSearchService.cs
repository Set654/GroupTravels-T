using System.Globalization;
using TripService.Application.Flights.DTOs;
using TripService.Application.Flights.Interfaces;
using TripService.Application.Trips;

namespace TripService.Application.Flights;

public sealed class FlightSearchService
{
    private readonly ITripRepository _trips;
    private readonly IFlightSearchClient _client;

    public FlightSearchService(ITripRepository trips, IFlightSearchClient client)
    {
        _trips = trips;
        _client = client;
    }

    public async Task<FlightSearchResponseDto?> SearchAsync(
        int userId, int tripId, string? origin, string? destination,
        string? departureDate, CancellationToken ct)
    {
        if (await _trips.GetAccessAsync(userId, tripId, ct) is null)
            return null;

        var from = NormalizeIata(origin);
        var to = NormalizeIata(destination);
        if (from == to)
            throw new ArgumentException("Пункты отправления и назначения должны различаться.");

        if (!DateOnly.TryParseExact(departureDate, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ||
            date < DateOnly.FromDateTime(DateTime.UtcNow))
            throw new ArgumentException("Укажите дату в формате YYYY-MM-DD, не ранее текущей даты UTC.");

        var result = await _client.SearchAsync(from, to, date, ct);
        return new FlightSearchResponseDto
        {
            Source = result.Source,
            DataType = result.DataType,
            Currency = result.Currency,
            Flights = result.Flights.OrderBy(f => f.Price).ToList()
        };
    }

    private static string NormalizeIata(string? value)
    {
        var code = value?.Trim().ToUpperInvariant();
        if (code is null || code.Length != 3 || code.Any(c => c < 'A' || c > 'Z'))
            throw new ArgumentException("IATA-код должен содержать три латинские буквы.");
        return code;
    }
}
