using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OptionsFactory = Microsoft.Extensions.Options.Options;
using TripService.Application.Receipts;
using TripService.Infrastructure.Configuration;
using TripService.Infrastructure.Receipts;

namespace TripService.Infrastructure.Tests.Receipts;

public sealed class ReceiptRecognitionClientTests
{
    private const string Key = "ocr-fixture-key-0123456789abcdef01234567";
    private const string Valid = """{"suggestedAmount":3450.00,"suggestedTitle":"Кафе","suggestedCategory":"Food","currency":"RUB"}""";
    private static MemoryStream Image() => new(new byte[] { 255, 216, 255, 1 });

    [Fact]
    public async Task SendsMultipartFileAndKey()
    {
        using var http = Http(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/internal/ocr/recognize", request.RequestUri!.PathAndQuery);
            Assert.Equal(Key, Assert.Single(request.Headers.GetValues("X-Internal-Api-Key")));
            var multipart = Assert.IsType<MultipartFormDataContent>(request.Content);
            var file = Assert.Single(multipart);
            Assert.Equal("file", file.Headers.ContentDisposition!.Name!.Trim('"'));
            Assert.Equal("receipt.jpg", file.Headers.ContentDisposition.FileName!.Trim('"'));
            Assert.Equal("image/jpeg", file.Headers.ContentType!.MediaType);
            Assert.Equal(new byte[] { 255, 216, 255, 1 }, await file.ReadAsByteArrayAsync(ct));
            return Json(200, Valid);
        });
        using var image = Image();
        Assert.Equal(new OcrResult(3450m, "Кафе", "Food", "RUB"), await Client(http).RecognizeAsync(image, "image/jpeg", default));
    }

    [Fact]
    public async Task ExplicitNulls_AreAccepted()
    {
        using var http = Http((_, _) => Task.FromResult(Json(200, """{"suggestedAmount":null,"suggestedTitle":"Магазин","suggestedCategory":"Other","currency":null}""")));
        using var image = Image();
        Assert.Equal(new OcrResult(null, "Магазин", "Other", null), await Client(http).RecognizeAsync(image, "image/png", default));
    }

    [Theory]
    [InlineData("413.70", "null", null)]
    [InlineData("12.50", "\"USD\"", "USD")]
    public async Task AmountWithUnknownOrForeignCurrency_IsDeserialized(string amount, string currencyJson, string? currency)
    {
        string body = $$"""{"suggestedAmount":{{amount}},"suggestedTitle":null,"suggestedCategory":"Food","currency":{{currencyJson}}}""";
        using var http = Http((_, _) => Task.FromResult(Json(200, body)));
        using var image = Image();
        decimal value = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(new OcrResult(value, null, "Food", currency),
            await Client(http).RecognizeAsync(image, "image/jpeg", default));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"suggestedAmount":null,"suggestedTitle":"x","suggestedCategory":"Other"}""")]
    [InlineData("""{"suggestedTitle":"x","suggestedCategory":"Other","currency":null}""")]
    [InlineData("""{"suggestedAmount":10,"suggestedCategory":"Other","currency":"RUB"}""")]
    [InlineData("""{"suggestedAmount":10,"suggestedTitle":null,"suggestedCategory":null,"currency":"RUB"}""")]
    [InlineData("""{"suggestedAmount":"10","suggestedTitle":null,"suggestedCategory":"Other","currency":"RUB"}""")]
    [InlineData("""{"suggestedAmount":10,"suggestedTitle":null,"suggestedCategory":"Other","currency":"RUB","date":"2026-12-15"}""")]
    [InlineData("not json")]
    public async Task InvalidSchema_Returns502(string body)
    {
        using var http = Http((_, _) => Task.FromResult(Json(200, body)));
        using var image = Image();
        var error = await Assert.ThrowsAsync<ReceiptRecognitionException>(() => Client(http).RecognizeAsync(image, "image/jpeg", default));
        Assert.Equal(502, error.StatusCode);
        Assert.Equal("OCR_SERVICE_ERROR", error.ErrorCode);
    }

    [Theory]
    [InlineData(400, "INVALID_RECEIPT_FILE", 400, "INVALID_RECEIPT_FILE")]
    [InlineData(401, "UNAUTHORIZED", 502, "OCR_SERVICE_ERROR")]
    [InlineData(413, "RECEIPT_TOO_LARGE", 413, "RECEIPT_TOO_LARGE")]
    [InlineData(415, "UNSUPPORTED_RECEIPT_TYPE", 415, "UNSUPPORTED_RECEIPT_TYPE")]
    [InlineData(422, "RECEIPT_NOT_RECOGNIZED", 502, "OCR_SERVICE_ERROR")]
    [InlineData(422, "OCR_UNSUPPORTED_CURRENCY", 502, "OCR_SERVICE_ERROR")]
    [InlineData(503, "OCR_SERVICE_UNAVAILABLE", 502, "OCR_SERVICE_ERROR")]
    [InlineData(504, "OCR_TIMEOUT", 502, "OCR_SERVICE_ERROR")]
    [InlineData(400, "RECEIPT_TOO_LARGE", 502, "OCR_SERVICE_ERROR")]
    [InlineData(500, "UNKNOWN", 502, "OCR_SERVICE_ERROR")]
    public async Task MapsErrorByStatusAndCode(int upstreamStatus, string upstreamCode, int expectedStatus, string expectedCode)
    {
        using var http = Http((_, _) => Task.FromResult(Json(upstreamStatus, $$"""{"code":"{{upstreamCode}}","message":"private diagnostics"}""")));
        using var image = Image();
        var error = await Assert.ThrowsAsync<ReceiptRecognitionException>(() => Client(http).RecognizeAsync(image, "image/jpeg", default));
        Assert.Equal(expectedStatus, error.StatusCode);
        Assert.Equal(expectedCode, error.ErrorCode);
        Assert.DoesNotContain("private diagnostics", error.Message);
    }

    [Fact]
    public async Task MissingConfiguration_DoesNotSend()
    {
        using var http = Http((_, _) => throw new InvalidOperationException("Unexpected send"));
        using var image = Image();
        var client = new ReceiptRecognitionClient(http, OptionsFactory.Create(new PythonOcrOptions()));
        Assert.Equal(502, (await Assert.ThrowsAsync<ReceiptRecognitionException>(() => client.RecognizeAsync(image, "image/jpeg", default))).StatusCode);
    }

    [Fact]
    public async Task ConnectionFailure_DoesNotRetry()
    {
        int calls = 0;
        using var http = Http((_, _) => { calls++; throw new HttpRequestException("private diagnostics"); });
        using var image = Image();
        var error = await Assert.ThrowsAsync<ReceiptRecognitionException>(() => Client(http).RecognizeAsync(image, "image/jpeg", default));
        Assert.Equal(502, error.StatusCode);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Timeout_IsMappedTo502()
    {
        using var http = Http(async (_, ct) => { await Task.Delay(Timeout.InfiniteTimeSpan, ct); return Json(200, Valid); });
        http.Timeout = TimeSpan.FromMilliseconds(100);
        using var image = Image();
        Assert.Equal(502, (await Assert.ThrowsAsync<ReceiptRecognitionException>(() => Client(http).RecognizeAsync(image, "image/jpeg", default))).StatusCode);
    }

    [Fact]
    public async Task CallerCancellation_IsPropagated()
    {
        using var http = Http(async (_, ct) => { await Task.Delay(Timeout.InfiniteTimeSpan, ct); return Json(200, Valid); });
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        using var image = Image();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(http).RecognizeAsync(image, "image/jpeg", cancel.Token));
    }

    [Fact]
    public void AddPersistence_ConfiguresOcrClientWithoutRequiredSecrets()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=GroupTravels_Test"
        }).Build();
        using var provider = new ServiceCollection().AddPersistence(config).BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.IsType<ReceiptRecognitionClient>(scope.ServiceProvider.GetRequiredService<IReceiptRecognitionClient>());
        using var http = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IReceiptRecognitionClient));
        Assert.Equal(Timeout.InfiniteTimeSpan, http.Timeout);
        Assert.Equal(64L * 1024, http.MaxResponseContentBufferSize);
        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(nameof(IReceiptRecognitionClient));
        while (handler is DelegatingHandler delegatingHandler) handler = delegatingHandler.InnerHandler!;
        Assert.False(Assert.IsType<HttpClientHandler>(handler).AllowAutoRedirect);
    }

    private static ReceiptRecognitionClient Client(HttpClient http) => new(http,
        OptionsFactory.Create(new PythonOcrOptions { BaseUrl = "http://localhost:8002/", ApiKey = Key }));
    private static HttpClient Http(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => new(new StubHandler(send));
    private static HttpResponseMessage Json(int status, string body) => new((HttpStatusCode)status)
        { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => send(request, ct);
    }
}
