
using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using TripService.Infrastructure.Configuration;
using TripService.Infrastructure.Flights;
using Xunit;
using System.Text.Json.Nodes;

namespace TripService.Infrastructure.Tests.Flights;

public class FlightSearchClientTests
{
    private const string ValidFlightJson = """
{
    "source": "Aviasales",
    "dataType": "cached_offers",
    "currency": "RUB",
    "flights": [
        {
            "origin": "MOW",
            "destination": "LED",
            "departureDate": "2026-12-10",
            "departureAt": null,
            "airline": null,
            "flightNumber": null,
            "price": 4500.00,
            "currency": "RUB",
            "transfers": null,
            "durationMinutes": null,
            "bookingUrl": null
        }
    ]
}
""";
    [Fact]
    public async Task SearchAsync_SendsCorrectRequest()
    {
        using var handler = new FakeHttpHandler();

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var result = await client.SearchAsync(
            "MOW",
            "LED",
            new DateOnly(2026, 12, 10));

        Assert.Equal(HttpMethod.Get, handler.Method);
        Assert.Equal(
            "/internal/flights/search?origin=MOW&destination=LED&departureDate=2026-12-10",
            handler.RequestUri);

        Assert.Equal("test-internal-key", handler.ApiKey);
        Assert.Empty(result.Flights);
        Assert.Equal("RUB", result.Currency);

    }

    [Theory]
    [InlineData(400, 400, "INVALID_SEARCH_PARAMETERS")]
    [InlineData(401, 502, "FLIGHT_INTEGRATION_AUTH_ERROR")]
    [InlineData(403, 502, "FLIGHT_PROVIDER_ERROR")]
    [InlineData(429, 502, "FLIGHT_PROVIDER_ERROR")]
    [InlineData(500, 502, "FLIGHT_PROVIDER_ERROR")]
    [InlineData(502, 502, "FLIGHT_PROVIDER_ERROR")]
    [InlineData(503, 503, "FLIGHT_SERVICE_UNAVAILABLE")]
    [InlineData(504, 504, "FLIGHT_SEARCH_TIMEOUT")]
    public async Task SearchAsync_WhenPythonReturnsError_ThrowsExpectedException(
    int pythonStatus,
    int expectedStatus,
    string expectedErrorCode)
    {
        using var handler = new StatusCodeHttpHandler(
            (HttpStatusCode)pythonStatus);

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/")
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var exception = await Assert.ThrowsAsync<FlightSearchException>(
            () => client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10)));

        Assert.Equal(expectedStatus, exception.StatusCode);
        Assert.Equal(expectedErrorCode, exception.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_WhenPythonReturnsInvalidJson_Throws502()
    {
        using var handler = new InvalidJsonHttpHandler();

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/")
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var exception = await Assert.ThrowsAsync<FlightSearchException>(
            () => client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10)));

        Assert.Equal(502, exception.StatusCode);
        Assert.Equal(
            "INVALID_FLIGHT_SERVICE_RESPONSE",
            exception.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_WhenPythonTimesOut_Throws504()
    {
        using var handler = new TimeoutHttpHandler();

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/"),
            Timeout = TimeSpan.FromMilliseconds(100)
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var exception = await Assert.ThrowsAsync<FlightSearchException>(
            () => client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10)));

        Assert.Equal(504, exception.StatusCode);
        Assert.Equal("FLIGHT_SEARCH_TIMEOUT", exception.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_WhenPythonIsUnavailable_Throws503()
    {
        using var handler = new ConnectionErrorHttpHandler();

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/")
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var exception = await Assert.ThrowsAsync<FlightSearchException>(
            () => client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10)));

        Assert.Equal(503, exception.StatusCode);
        Assert.Equal("FLIGHT_SERVICE_UNAVAILABLE", exception.ErrorCode);
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""
    {
        "source": "Aviasales",
        "dataType": "cached_offers",
        "currency": "RUB"
    }
    """)]
    [InlineData("""
    {
        "source": "Aviasales",
        "dataType": "cached_offers",
        "currency": "RUB",
        "flights": null
    }
    """)]
    [InlineData("""
    {
        "source": "Aviasales",
        "dataType": "cached_offers",
        "currency": "RUB",
        "flights": [null]
    }
    """)]
    [InlineData("""
    {
        "source": "Unknown",
        "dataType": "cached_offers",
        "currency": "RUB",
        "flights": []
    }
    """)]
    [InlineData("""
    {
        "source": "Aviasales",
        "dataType": "unknown",
        "currency": "RUB",
        "flights": []
    }
    """)]
    [InlineData("""
    {
        "source": "Aviasales",
        "dataType": "cached_offers",
        "currency": "USD",
        "flights": []
    }
    """)]
    public async Task SearchAsync_WhenResponseStructureIsInvalid_Throws502(
    string json)
    {
        using var handler = new JsonResponseHttpHandler(json);

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/")
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var exception = await Assert.ThrowsAsync<FlightSearchException>(
            () => client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10)));

        Assert.Equal(502, exception.StatusCode);

        Assert.Equal(
            "INVALID_FLIGHT_SERVICE_RESPONSE",
            exception.ErrorCode);
    }
    [Theory]
    [InlineData("price", "-100")]
    [InlineData("price", "0")]
    [InlineData("price", "4500.001")]
    [InlineData("currency", "\"USD\"")]
    [InlineData("origin", "\"KZN\"")]
    [InlineData("destination", "\"KZN\"")]
    [InlineData("departureDate", "\"2026-12-11\"")]
    [InlineData("transfers", "-1")]
    [InlineData("durationMinutes", "-90")]
    [InlineData("departureAt", "\"2026-12-10T10:30:00+03:00\"")]
    [InlineData("bookingUrl", "\"invalid-url\"")]
    [InlineData("bookingUrl", "\"ftp://example.com\"")]
    [InlineData("bookingUrl", "\"http://www.aviasales.ru/search/example\"")]
    [InlineData("bookingUrl", "\"https://example.org/search/example\"")]
    [InlineData("bookingUrl", "\"https://aviasales.ru.example.org/search/example\"")]
    [InlineData("bookingUrl", "\"https://fake.aviasales.ru/search/example\"")]

    [InlineData("bookingUrl", "\"https://www.aviasales.ru/other/example\"")]
    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/\"")]

    [InlineData("bookingUrl", "\"https://www.aviasales.ru:8443/search/example\"")]
    [InlineData("bookingUrl", "\"https://user@www.aviasales.ru/search/example\"")]
    [InlineData("bookingUrl", "\"https://@www.aviasales.ru/search/example\"")]

    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/example#fragment\"")]
    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/example#\"")]

    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/ex ample\"")]
    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/ex\\\\ample\"")]

    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/../example\"")]
    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/./example\"")]
    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/%2e%2e/example\"")]
    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/%25252e%25252e/example\"")]

    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/%5c/example\"")]
    [InlineData("bookingUrl", "\"https://www.aviasales.ru/search/%0a/example\"")]

    [InlineData("bookingUrl", "\"/search/example\"")]
    [InlineData("bookingUrl", "\"\"")]
    [InlineData("price", null)]
    [InlineData("airline", null)]
    public async Task SearchAsync_WhenFlightIsInvalid_Throws502(
    string propertyName,
    string? jsonValue)
    {
        var root = JsonNode.Parse(ValidFlightJson)!;

        var flight = root["flights"]!
            .AsArray()[0]!
            .AsObject();

        if (jsonValue is null)
        {
            flight.Remove(propertyName);
        }
        else
        {
            flight[propertyName] = JsonNode.Parse(jsonValue);
        }

        using var handler = new JsonResponseHttpHandler(
            root.ToJsonString());

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/")
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var exception = await Assert.ThrowsAsync<FlightSearchException>(
            () => client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10)));

        Assert.Equal(502, exception.StatusCode);

        Assert.Equal(
            "INVALID_FLIGHT_SERVICE_RESPONSE",
            exception.ErrorCode);
    }
    [Fact]
    public async Task SearchAsync_WhenFlightIsValid_ReturnsFlight()
    {
        using var handler = new JsonResponseHttpHandler(
            ValidFlightJson);

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/")
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var result = await client.SearchAsync(
            "MOW",
            "LED",
            new DateOnly(2026, 12, 10));

        Assert.Equal("Aviasales", result.Source);
        Assert.Equal("cached_offers", result.DataType);
        Assert.Equal("RUB", result.Currency);

        var flight = Assert.Single(result.Flights);

        Assert.Equal("MOW", flight.Origin);
        Assert.Equal("LED", flight.Destination);
        Assert.Equal(new DateOnly(2026, 12, 10), flight.DepartureDate);
        Assert.Equal(4500m, flight.Price);
        Assert.Equal("RUB", flight.Currency);

        Assert.Null(flight.DepartureAt);
        Assert.Null(flight.Airline);
        Assert.Null(flight.FlightNumber);
        Assert.Null(flight.Transfers);
        Assert.Null(flight.DurationMinutes);
        Assert.Null(flight.BookingUrl);
    }
    [Theory]
    [InlineData(0, 2000)]
    [InlineData(650, 650)]
    public async Task SearchAsync_WhenTotalTimeoutExceeded_Throws504(
    int headersDelayMs,
    int bodyDelayMs)
    {
        using var handler = new SlowBodyHttpHandler(
            headersDelayMs,
            bodyDelayMs);

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/"),
            Timeout = TimeSpan.FromSeconds(1)
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var exception = await Assert.ThrowsAsync<FlightSearchException>(
            () => client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10)));

        Assert.True(handler.Body.ReadStarted);

        Assert.Equal(504, exception.StatusCode);

        Assert.Equal(
            "FLIGHT_SEARCH_TIMEOUT",
            exception.ErrorCode);
    }
    [Fact]
    public async Task SearchAsync_WhenCallerCancelsDuringBodyRead_ThrowsCancellation()
    {
        using var cancellationSource =
            new CancellationTokenSource();

        using var handler = new SlowBodyHttpHandler(
            0,
            2000,
            () => cancellationSource.Cancel());

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10),
                cancellationSource.Token));

        Assert.True(handler.Body.ReadStarted);
        Assert.True(cancellationSource.IsCancellationRequested);
    }
    [Fact]
    public async Task SearchAsync_WhenResponseBodyIsInterrupted_Throws502()
    {
        using var handler = new BrokenBodyHttpHandler();

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/"),
            Timeout = TimeSpan.FromSeconds(30)
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var exception = await Assert.ThrowsAsync<FlightSearchException>(
            () => client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10)));

        Assert.True(handler.Body.ReadCount >= 2);

        Assert.Equal(502, exception.StatusCode);

        Assert.Equal(
            "INVALID_FLIGHT_SERVICE_RESPONSE",
            exception.ErrorCode);

        Assert.IsType<HttpIOException>(
            exception.InnerException);
    }
    [Theory]
    [InlineData("https://aviasales.ru/search/example")]
    [InlineData("https://www.aviasales.ru/search/example")]
    [InlineData("https://aviasales.com/search/example")]
    [InlineData("https://www.aviasales.com/search/example")]
    [InlineData("https://www.aviasales.ru:443/search/example")]
    [InlineData("https://www.aviasales.ru/search/example?marker=123&currency=RUB")]
    [InlineData("https://www.aviasales.ru/search/MOW1512LED1")]
    [InlineData("https://www.aviasales.ru/search/example%2D123")]
    [InlineData("https://WWW.AVIASALES.RU/search/example")]
    [InlineData(null)]
    public async Task SearchAsync_WhenBookingUrlIsValid_ReturnsFlight(
    string? bookingUrl)
    {
        var root = JsonNode.Parse(ValidFlightJson)!;

        var flight = root["flights"]!
            .AsArray()[0]!
            .AsObject();

        flight["bookingUrl"] = bookingUrl;

        using var handler = new JsonResponseHttpHandler(
            root.ToJsonString());

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/")
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        var result = await client.SearchAsync(
            "MOW",
            "LED",
            new DateOnly(2026, 12, 10));

        var returnedFlight = Assert.Single(result.Flights);

        Assert.Equal(
            bookingUrl,
            returnedFlight.BookingUrl);
    }
    [Theory]
    [InlineData(16384, true)]
    [InlineData(16385, false)]
    public async Task SearchAsync_WhenBookingUrlHasBoundaryLength_ValidatesLength(
    int length,
    bool expectedValid)
    {
        const string prefix =
            "https://www.aviasales.ru/search/";

        var bookingUrl = prefix +
            new string('a', length - prefix.Length);

        var root = JsonNode.Parse(ValidFlightJson)!;

        var flight = root["flights"]!
            .AsArray()[0]!
            .AsObject();

        flight["bookingUrl"] = bookingUrl;

        using var handler = new JsonResponseHttpHandler(
            root.ToJsonString());

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://localhost:8000/")
        };

        var options = Microsoft.Extensions.Options.Options.Create(
            new PythonFlightSearchOptions
            {
                ApiKey = "test-internal-key"
            });

        var client = new FlightSearchClient(httpClient, options);

        if (expectedValid)
        {
            var result = await client.SearchAsync(
                "MOW",
                "LED",
                new DateOnly(2026, 12, 10));

            var returnedFlight = Assert.Single(result.Flights);

            Assert.Equal(
                bookingUrl,
                returnedFlight.BookingUrl);
        }
        else
        {
            var exception =
                await Assert.ThrowsAsync<FlightSearchException>(
                    () => client.SearchAsync(
                        "MOW",
                        "LED",
                        new DateOnly(2026, 12, 10)));

            Assert.Equal(502, exception.StatusCode);

            Assert.Equal(
                "INVALID_FLIGHT_SERVICE_RESPONSE",
                exception.ErrorCode);
        }
    }
    private sealed class TimeoutHttpHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(
                TimeSpan.FromSeconds(10),
                cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class InvalidJsonHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        "{ invalid json",
                        Encoding.UTF8,
                        "application/json")
                });
        }
    }


    private sealed class StatusCodeHttpHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;

        public StatusCodeHttpHandler(HttpStatusCode statusCode)
        {
            _statusCode = statusCode;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(
                new HttpResponseMessage(_statusCode));
        }
    }


    private sealed class FakeHttpHandler : HttpMessageHandler
    {
        public HttpMethod? Method { get; private set; }

        public string? RequestUri { get; private set; }

        public string? ApiKey { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Method = request.Method;
            RequestUri = request.RequestUri?.PathAndQuery;

            if (request.Headers.TryGetValues(
                "X-Internal-Api-Key", out var values))
            {
                ApiKey = values.SingleOrDefault();
            }

            var json = """
            {
              "source": "Aviasales",
              "dataType": "cached_offers",
              "currency": "RUB",
              "flights": []
            }
            """;

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    json,
                    Encoding.UTF8,
                    "application/json")
            });
        }
    }
    private sealed class ConnectionErrorHttpHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            throw new HttpRequestException(
                "Тестовая ошибка подключения.");
        }
    }
    private sealed class JsonResponseHttpHandler : HttpMessageHandler
    {
        private readonly string _json;

        public JsonResponseHttpHandler(string json)
        {
            _json = json;
        }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(
                        _json,
                        Encoding.UTF8,
                        "application/json")
                });
        }
    }
    private sealed class SlowResponseStream : MemoryStream
    {
        private readonly int _delayMs;
        private readonly Action? _onRead;
        private bool _started;

        public bool ReadStarted => _started;

        public SlowResponseStream(
            string json,
            int delayMs,
            Action? onRead = null)
            : base(Encoding.UTF8.GetBytes(json))
        {
            _delayMs = delayMs;
            _onRead = onRead;
        }

        private async Task DelayOnceAsync(
            CancellationToken cancellationToken)
        {
            if (!_started)
            {
                _started = true;

                _onRead?.Invoke();

                await Task.Delay(
                    _delayMs,
                    cancellationToken);
            }
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            await DelayOnceAsync(cancellationToken);

            return await base.ReadAsync(
                buffer,
                cancellationToken);
        }

        public override async Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            await DelayOnceAsync(cancellationToken);

            return await base.ReadAsync(
                buffer,
                offset,
                count,
                cancellationToken);
        }
    }
    private sealed class SlowBodyHttpHandler : HttpMessageHandler
    {
        private readonly int _headersDelayMs;

        public SlowResponseStream Body { get; }

        public SlowBodyHttpHandler(
            int headersDelayMs,
            int bodyDelayMs,
            Action? onRead = null)
        {
            _headersDelayMs = headersDelayMs;

            Body = new SlowResponseStream(
                ValidFlightJson,
                bodyDelayMs,
                onRead);
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(
                _headersDelayMs,
                cancellationToken);

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(Body)
            };
        }
    }
    private sealed class BrokenResponseStream : MemoryStream
    {
        public int ReadCount { get; private set; }

        public BrokenResponseStream()
            : base(Encoding.UTF8.GetBytes(ValidFlightJson))
        {
        }

        private int ReadChunk(Span<byte> buffer)
        {
            ReadCount++;

            if (ReadCount > 1)
            {
                throw new HttpIOException(
                    HttpRequestError.ResponseEnded,
                    "Соединение оборвалось при чтении ответа.");
            }

            return base.Read(
                buffer[..Math.Min(buffer.Length, 16)]);
        }

        public override ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return ValueTask.FromResult(
                ReadChunk(buffer.Span));
        }

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(
                ReadChunk(buffer.AsSpan(offset, count)));
        }
    }
    private sealed class BrokenBodyHttpHandler : HttpMessageHandler
    {
        public BrokenResponseStream Body { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(Body)
                });
        }
    }
}
