using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using OptionsFactory = Microsoft.Extensions.Options.Options;
using TripService.Infrastructure.Authentication;
using TripService.Infrastructure.Configuration;

namespace TripService.Infrastructure.Tests.Authentication;

public sealed class SmsRuSenderTests
{
    private const string Phone = "+79990000001";
    private const string Number = "79990000001";
    private const string Code = "012345";
    private const string FakeApiId = "unit-test-api-id";
    private const string AcceptedResponse = """
        {"status":"OK","status_code":100,"sms":{"79990000001":{"status":"OK","status_code":100}}}
        """;

    [Fact]
    public async Task SendAsync_DefaultsToTestModeAndPostsCodeInForm()
    {
        using var http = CreateHttp(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(new Uri("https://sms.ru/sms/send"), request.RequestUri);
            Assert.Equal("application/x-www-form-urlencoded", request.Content!.Headers.ContentType?.MediaType);
            var form = ParseForm(await request.Content.ReadAsStringAsync(ct));
            Assert.Equal(5, form.Count);
            Assert.Equal(FakeApiId, form["api_id"]);
            Assert.Equal(Number, form["to"]);
            Assert.Equal("Т-Путешествия: код входа " + Code, form["msg"]);
            Assert.Equal("1", form["json"]);
            Assert.Equal("1", form["test"]);
            return Response(HttpStatusCode.OK, AcceptedResponse);
        });

        Assert.True(await CreateSender(http).SendAsync(Phone, Code, CancellationToken.None));
    }

    [Fact]
    public async Task SendAsync_InLiveModePostsTheConfiguredSender()
    {
        using var http = CreateHttp(async (request, ct) =>
        {
            var form = ParseForm(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal("TESTNAME", form["from"]);
            Assert.False(form.ContainsKey("test"));
            return Response(HttpStatusCode.OK, AcceptedResponse);
        });

        var options = new SmsRuOptions { ApiId = FakeApiId, Sender = " TESTNAME ", TestMode = false };
        Assert.True(await CreateSender(http, options).SendAsync(Phone, Code, CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, AcceptedResponse)]
    [InlineData(HttpStatusCode.TemporaryRedirect, AcceptedResponse)]
    [InlineData(HttpStatusCode.OK, """{"status":"ERROR","status_code":200}""")]
    [InlineData(HttpStatusCode.OK, """{"status":"OK","status_code":100,"sms":{"79990000001":{"status":"ERROR","status_code":207}}}""")]
    [InlineData(HttpStatusCode.OK, """{"status":"OK","status_code":100,"sms":{"79990000002":{"status":"OK","status_code":100}}}""")]
    [InlineData(HttpStatusCode.OK, """{"status":"OK","status_code":100}""")]
    [InlineData(HttpStatusCode.OK, "invalid response")]
    public async Task SendAsync_ReturnsFalseUnlessProviderAcceptedTheRecipient(HttpStatusCode status, string body)
    {
        using var http = CreateHttp((_, _) => Task.FromResult(Response(status, body)));

        Assert.False(await CreateSender(http).SendAsync(Phone, Code, CancellationToken.None));
    }

    [Fact]
    public async Task SendAsync_WithoutKeyDoesNotSend()
    {
        using var http = CreateHttp((_, _) => throw new InvalidOperationException("Unexpected HTTP request."));
        var sender = CreateSender(http, new SmsRuOptions { ApiId = " " });

        Assert.False(sender.IsAvailable);
        Assert.False(await sender.SendAsync(Phone, Code, CancellationToken.None));
    }

    [Fact]
    public async Task SendAsync_TransportFailureReturnsFalseWithoutRetrying()
    {
        var requests = 0;
        using var http = CreateHttp((_, _) =>
        {
            requests++;
            throw new HttpRequestException("Simulated network failure.");
        });

        Assert.False(await CreateSender(http).SendAsync(Phone, Code, CancellationToken.None));
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task SendAsync_TimeoutReturnsFalse()
    {
        using var http = CreateHttp(async (_, ct) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return Response(HttpStatusCode.OK, AcceptedResponse);
        });
        http.Timeout = TimeSpan.FromMilliseconds(50);

        Assert.False(await CreateSender(http).SendAsync(Phone, Code, CancellationToken.None));
    }

    [Fact]
    public async Task SendAsync_PropagatesCallerCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        using var http = CreateHttp((_, ct) =>
        {
            cancellation.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(ct);
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateSender(http).SendAsync(Phone, Code, cancellation.Token));
    }

    private static Dictionary<string, string> ParseForm(string body) =>
        body.Split('&')
            .Select(field => field.Split('=', 2))
            .ToDictionary(pair => WebUtility.UrlDecode(pair[0]), pair => WebUtility.UrlDecode(pair[1]));

    private static SmsRuSender CreateSender(HttpClient http, SmsRuOptions? options = null) =>
        new(http, OptionsFactory.Create(options ?? new SmsRuOptions { ApiId = FakeApiId }), NullLogger<SmsRuSender>.Instance);

    private static HttpResponseMessage Response(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpClient CreateHttp(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new StubHandler(send));

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            send(request, ct);
    }
}
