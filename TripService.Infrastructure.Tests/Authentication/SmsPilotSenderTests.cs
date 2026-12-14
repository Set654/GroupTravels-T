using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using TripService.Infrastructure.Authentication;
using TripService.Infrastructure.Configuration;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace TripService.Infrastructure.Tests.Authentication;

public sealed class SmsPilotSenderTests
{
    private const string Phone = "+79990000001";
    private const string Number = "79990000001";
    private const string Code = "012345";
    private const string FakeApiKey = "unit-test-apikey";
    private const string AcceptedResponse = """
        {"send":[{"server_id":"1000","phone":"79990000001","status":"0"}]}
        """;

    [Fact]
    public async Task SendAsync_DefaultsToTestModeAndUsesTheCommonOtpTemplate()
    {
        using var http = CreateHttp(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(new Uri("https://smspilot.ru/api.php"), request.RequestUri);
            Assert.Equal("application/x-www-form-urlencoded", request.Content!.Headers.ContentType?.MediaType);
            var form = ParseForm(await request.Content.ReadAsStringAsync(ct));
            Assert.Equal(6, form.Count);
            Assert.Equal(FakeApiKey, form["apikey"]);
            Assert.Equal(Number, form["to"]);
            Assert.Equal("INFORM", form["from"]);
            Assert.Equal("Код подтверждения: " + Code, form["send"]);
            Assert.Equal("json", form["format"]);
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

        var options = new SmsPilotOptions { ApiKey = FakeApiKey, Sender = " TESTNAME ", TestMode = false };
        Assert.True(await CreateSender(http, options).SendAsync(Phone, Code, CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, AcceptedResponse)]
    [InlineData(HttpStatusCode.TemporaryRedirect, AcceptedResponse)]
    [InlineData(HttpStatusCode.OK, """{"error":{"code":101}}""")]
    [InlineData(HttpStatusCode.OK, """{"send":[{"server_id":"1000","phone":"79990000001","status":"-2","error":"212"}]}""")]
    [InlineData(HttpStatusCode.OK, """{"send":[{"server_id":"1000","phone":"79990000001","status":0,"error":226}]}""")]
    [InlineData(HttpStatusCode.OK, """{"send":[{"server_id":"1000","phone":"79990000001","status":3}]}""")]
    [InlineData(HttpStatusCode.OK, """{"send":[{"server_id":"1000","phone":"79990000002","status":0}]}""")]
    [InlineData(HttpStatusCode.OK, """{"send":[{"phone":"79990000001","status":0}]}""")]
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
        var sender = CreateSender(http, new SmsPilotOptions { ApiKey = " " });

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

    private static SmsPilotSender CreateSender(HttpClient http, SmsPilotOptions? options = null) =>
        new(http, OptionsFactory.Create(options ?? new SmsPilotOptions { ApiKey = FakeApiKey }),
            NullLogger<SmsPilotSender>.Instance);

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
