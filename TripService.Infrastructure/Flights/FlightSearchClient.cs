
using System.Globalization;
using System.Net.Http;
using TripService.Application.Flights.DTOs;
using TripService.Application.Flights.Interfaces;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using TripService.Infrastructure.Configuration;
using System.IO;


namespace TripService.Infrastructure.Flights;

public sealed class FlightSearchClient : IFlightSearchClient
{
    private readonly HttpClient _httpClient;
    private readonly string _apiKey;

    public FlightSearchClient(
        HttpClient httpClient,
        IOptions<PythonFlightSearchOptions> options)
    {
        _httpClient = httpClient;
        _apiKey = !string.IsNullOrWhiteSpace(options.Value.ApiKey)
        ? options.Value.ApiKey
            : throw new ArgumentException(
             "Не настроен API-ключ Python-сервиса.");
    }

    public async Task<FlightSearchResponseDto> SearchAsync(
        string origin,
        string destination,
        DateOnly departureDate,
        CancellationToken cancellationToken = default)
    {
        string date = departureDate.ToString(
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture);

        string url =
            $"/internal/flights/search" +
            $"?origin={Uri.EscapeDataString(origin)}" +
            $"&destination={Uri.EscapeDataString(destination)}" +
            $"&departureDate={date}";

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            url);
        request.Headers.Add(
            "X-Internal-Api-Key",
            _apiKey);

        using var timeoutCts =
    CancellationTokenSource.CreateLinkedTokenSource(
        cancellationToken);

        timeoutCts.CancelAfter(_httpClient.Timeout);

        var requestToken = timeoutCts.Token;
        HttpResponseMessage response;

        try
        {
            response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                requestToken);
        }
        catch (OperationCanceledException ex)
            when (!cancellationToken.IsCancellationRequested)
        {
            throw new FlightSearchException(
                504,
                "FLIGHT_SEARCH_TIMEOUT",
                "Python-сервис не ответил вовремя.",
                ex);
        }
        catch (HttpRequestException ex)
        {
            throw new FlightSearchException(
                503,
                "FLIGHT_SERVICE_UNAVAILABLE",
                "Не удалось подключиться к Python-сервису.",
                ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                int statusCode = (int)response.StatusCode;

                throw statusCode switch
                {
                    400 => new FlightSearchException(
                        400,
                        "INVALID_SEARCH_PARAMETERS",
                        "Некорректные параметры поиска авиабилетов."),

                    401 => new FlightSearchException(
                        502,
                        "FLIGHT_INTEGRATION_AUTH_ERROR",
                        "Ошибка взаимодействия с сервисом авиапоиска."),

                    503 => new FlightSearchException(
                        503,
                        "FLIGHT_SERVICE_UNAVAILABLE",
                        "Сервис авиапоиска временно недоступен."),

                    504 => new FlightSearchException(
                        504,
                        "FLIGHT_SEARCH_TIMEOUT",
                        "Превышено время ожидания результатов поиска."),

                    _ => new FlightSearchException(
                        502,
                        "FLIGHT_PROVIDER_ERROR",
                        "Ошибка сервиса авиапоиска.")
                };
            }

            try
            {
                var flightResponse = await response.Content
                    .ReadFromJsonAsync<FlightSearchResponseDto>(
                        cancellationToken: requestToken);

                if (flightResponse is null)
                {
                    throw new FlightSearchException(
                        502,
                        "INVALID_FLIGHT_SERVICE_RESPONSE",
                        "Python-сервис вернул пустой JSON.");
                }
                ValidateResponse(
                    flightResponse,
                    origin,
                    destination,
                    departureDate);
                return flightResponse;
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new FlightSearchException(
                    502,
                    "INVALID_FLIGHT_SERVICE_RESPONSE",
                    "Python-сервис вернул некорректный JSON.",
                    ex);
            }
            catch (IOException ex)
            {
                throw new FlightSearchException(
                    502,
                    "INVALID_FLIGHT_SERVICE_RESPONSE",
                    "Не удалось полностью прочитать ответ Python-сервиса.",
                    ex);
            }
            catch (HttpRequestException ex)
            {
                throw new FlightSearchException(
                    502,
                    "INVALID_FLIGHT_SERVICE_RESPONSE",
                    "Ошибка при чтении ответа Python-сервиса.",
                    ex);
            }
            catch (OperationCanceledException ex)
                when (!cancellationToken.IsCancellationRequested)
            {
                throw new FlightSearchException(
                    504,
                    "FLIGHT_SEARCH_TIMEOUT",
                    "Превышено время чтения ответа Python-сервиса.",
                    ex);
            }
        }
    }
    private static void ValidateResponse(
    FlightSearchResponseDto response,
    string origin,
    string destination,
    DateOnly departureDate)
    {
        if (response.Source != "Aviasales" ||
            response.DataType != "cached_offers" ||
            response.Currency != "RUB" ||
            response.Flights is null)
        {
            throw InvalidResponse();
        }

        foreach (var flight in response.Flights)
        {
            if (flight is null)
            {
                throw InvalidResponse();
            }

            if (!string.Equals(
                    flight.Origin,
                    origin,
                    StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(
                    flight.Destination,
                    destination,
                    StringComparison.OrdinalIgnoreCase) ||
                flight.DepartureDate != departureDate)
            {
                throw InvalidResponse();
            }

            if (flight.Price <= 0 ||
                decimal.Round(flight.Price, 2) != flight.Price ||
                flight.Currency != "RUB")
            {
                throw InvalidResponse();
            }

            if (flight.Transfers < 0 ||
                flight.DurationMinutes < 0)
            {
                throw InvalidResponse();
            }

            if (flight.DepartureAt.HasValue &&
                flight.DepartureAt.Value.Offset != TimeSpan.Zero)
            {
                throw InvalidResponse();
            }

            if (flight.BookingUrl is not null &&
                !IsValidBookingUrl(flight.BookingUrl))
            {
                throw InvalidResponse();
            }
        }
    }
    private static bool IsValidBookingUrl(string bookingUrl)
    {
        const string httpsPrefix = "https://";

        if (string.IsNullOrEmpty(bookingUrl) ||
            bookingUrl.Length > 16384 ||
            !bookingUrl.StartsWith(
                httpsPrefix,
                StringComparison.OrdinalIgnoreCase) ||
            bookingUrl.Contains('#') ||
            bookingUrl.Any(c =>
                char.IsWhiteSpace(c) ||
                char.IsControl(c) ||
                c == '\\'))
        {
            return false;
        }

        if (!Uri.TryCreate(
                bookingUrl,
                UriKind.Absolute,
                out var bookingUri))
        {
            return false;
        }

        if (bookingUri.Scheme != Uri.UriSchemeHttps ||
            !bookingUri.IsDefaultPort ||
            !string.IsNullOrEmpty(bookingUri.UserInfo))
        {
            return false;
        }

        if (bookingUri.Host is not (
            "aviasales.ru" or
            "www.aviasales.ru" or
            "aviasales.com" or
            "www.aviasales.com"))
        {
            return false;
        }

        // Получаем исходный путь до нормализации Uri.
        var pathStart = bookingUrl.IndexOfAny(
            new[] { '/', '?' },
            httpsPrefix.Length);

        if (pathStart < 0 ||
            bookingUrl[pathStart] != '/')
        {
            return false;
        }

        var authority = bookingUrl[
            httpsPrefix.Length..pathStart];

        if (!authority.Equals(
                bookingUri.Host,
                StringComparison.OrdinalIgnoreCase) &&
            !authority.Equals(
                bookingUri.Host + ":443",
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var queryStart = bookingUrl.IndexOf(
            '?',
            pathStart);

        var decodedPath = queryStart < 0
            ? bookingUrl[pathStart..]
            : bookingUrl[pathStart..queryStart];

        // Три этапа декодирования, как на стороне Python.
        for (var i = 0; i < 3; i++)
        {
            decodedPath = Uri.UnescapeDataString(decodedPath);
        }

        if (!decodedPath.StartsWith(
                "/search/",
                StringComparison.Ordinal) ||
            decodedPath == "/search/" ||
            decodedPath.Split('/').Any(
                segment => segment is "." or "..") ||
            decodedPath.Any(c =>
                char.IsWhiteSpace(c) ||
                char.IsControl(c) ||
                c == '\\'))
        {
            return false;
        }

        return true;
    }
    private static FlightSearchException InvalidResponse()
    {
        return new FlightSearchException(
            502,
            "INVALID_FLIGHT_SERVICE_RESPONSE",
            "Сервис авиапоиска вернул некорректные данные.");
    }
}
