using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OptionsFactory = Microsoft.Extensions.Options.Options;
using TripService.Application.Places;
using TripService.Infrastructure.Configuration;
using TripService.Infrastructure.Places;

namespace TripService.Infrastructure.Tests.Places;

public class PlacesClientTests
{
    private const string ApiKey = "test-fixture-places-key-0123456789abcdef";

    private const string CityJson = """
        {"sourceId":"minsk-1","name":"Минск","country":null,"countryCode":"by","state":null,
         "displayName":"Минск, Беларусь","latitude":53.9,"longitude":27.56,"confidence":0.95}
        """;

    private const string AttributionJson = """
        {"name":"Geoapify","url":"https://www.geoapify.com/"}
        """;

    private const string PlaceJson = """
        {"source":"Geoapify","sourceId":null,"name":null,"address":null,"latitude":53.9,"longitude":27.56,
         "categories":["entertainment.museum"],"distanceMeters":null,"description":null,"sourceUrl":null}
        """;

    [Fact]
    public async Task GetCategoriesAsync_SendsInternalKeyAndReturnsCategories()
    {
        using var http = CreateHttp((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("/internal/places/categories", request.RequestUri!.PathAndQuery);
            Assert.Equal(ApiKey, Assert.Single(request.Headers.GetValues("X-Internal-Api-Key")));
            return Task.FromResult(Json(HttpStatusCode.OK, """{"categories":[{"code":"sights","name":"Достопримечательности"}]}"""));
        });

        var result = await CreateClient(http).GetCategoriesAsync();

        Assert.Equal(new PlaceCategory("sights", "Достопримечательности"), Assert.Single(result.Categories));
    }

    [Fact]
    public async Task FindCitiesAsync_EncodesQueryAndReturnsAttribution()
    {
        const string query = "Минск & область";
        using var http = CreateHttp((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal($"/internal/places/cities?query={Uri.EscapeDataString(query)}&countryCode=BY",
                request.RequestUri!.PathAndQuery);
            return Task.FromResult(Json(HttpStatusCode.OK,
                $$"""{"source":"Geoapify","cities":[{{CityJson}}],"attributions":[{{AttributionJson}}]}"""));
        });

        var result = await CreateClient(http).FindCitiesAsync(query, "BY");

        Assert.Equal("minsk-1", Assert.Single(result.Cities).SourceId);
        Assert.Equal("https://www.geoapify.com/", Assert.Single(result.Attributions).Url);
    }

    [Fact]
    public async Task SearchAsync_WhenCityIsAmbiguous_ReturnsCandidatesAndSupportsExplicitRetry()
    {
        var query = new PlacesSearchQuery("Минск", "by");
        var calls = 0;
        using var http = CreateHttp((request, _) =>
        {
            calls++;
            Assert.Equal(HttpMethod.Get, request.Method);
            var expected = "/internal/places/search?city=" + Uri.EscapeDataString(query.City) + "&countryCode=by";
            var common = "&category=sights&limit=20&sort=distance";

            if (calls == 1)
            {
                Assert.Equal(expected + common, request.RequestUri!.PathAndQuery);
                return Task.FromResult(Json(HttpStatusCode.Conflict,
                    $$"""{"code":"CITY_SELECTION_REQUIRED","message":"Выберите город.","candidates":[{{CityJson}}]}"""));
            }

            Assert.Equal(expected + "&cityId=minsk-1" + common, request.RequestUri!.PathAndQuery);
            return Task.FromResult(Json(HttpStatusCode.OK, SearchJson("")));
        });
        var client = CreateClient(http);

        var error = await Assert.ThrowsAsync<PlacesServiceException>(() => client.SearchAsync(query));

        Assert.Equal(409, error.StatusCode);
        Assert.Equal("CITY_SELECTION_REQUIRED", error.ErrorCode);
        Assert.Equal("Минск, Беларусь", Assert.Single(error.Candidates).DisplayName);
        Assert.Equal(1, calls);

        var result = await client.SearchAsync(query with { CityId = error.Candidates[0].SourceId });
        Assert.Empty(result.Places);
        Assert.Equal("minsk-1", result.City.SourceId);
        Assert.Single(result.Attributions);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task SearchAsync_PreservesNullableFieldsAndAttribution()
    {
        using var http = CreateHttp((_, _) => Task.FromResult(Json(HttpStatusCode.OK, SearchJson(PlaceJson))));

        var result = await CreateClient(http).SearchAsync(new PlacesSearchQuery("Минск"));

        var place = Assert.Single(result.Places);
        Assert.Null(place.Name);
        Assert.Null(place.Address);
        Assert.Null(place.SourceUrl);
        Assert.Equal("entertainment.museum", Assert.Single(place.Categories));
        Assert.Equal(new PlaceAttribution("Geoapify", "https://www.geoapify.com/"), Assert.Single(result.Attributions));
    }

    [Fact]
    public async Task ImportAsync_PostsUserLinkAndReturnsCanonicalLinkWithAttribution()
    {
        const string sourceUrl = "https://en.m.wikipedia.org/wiki/Eiffel_Tower#History";
        const string canonical = "https://en.wikipedia.org/wiki/Eiffel_Tower";
        using var http = CreateHttp(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/internal/places/import", request.RequestUri!.PathAndQuery);
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
            var body = await request.Content.ReadFromJsonAsync<JsonObject>(ct);
            Assert.Equal(sourceUrl, body!["sourceUrl"]!.GetValue<string>());
            Assert.Single(body);

            var place = JsonNode.Parse(PlaceJson)!.AsObject();
            place["source"] = "Wikipedia";
            place["sourceUrl"] = canonical;
            return Json(HttpStatusCode.OK,
                $$"""{"place":{{place.ToJsonString()}},"attributions":[{"name":"Wikipedia","url":"{{canonical}}"}]}""");
        });

        var result = await CreateClient(http).ImportAsync(sourceUrl);

        Assert.Equal(canonical, result.Place.SourceUrl);
        Assert.Equal(canonical, Assert.Single(result.Attributions).Url);
    }

    [Theory]
    [InlineData("name", null)]
    [InlineData("longitude", "181")]
    [InlineData("latitude", "\"53.9\"")]
    [InlineData("distanceMeters", "-1")]
    [InlineData("categories", "null")]
    [InlineData("categories", "[null]")]
    [InlineData("source", "\"Wikipedia\"")]
    [InlineData("sourceUrl", "\"https://example.com/\"")]
    public async Task SearchAsync_WhenPlaceViolatesContract_RejectsWholeResponse(string field, string? json)
    {
        var invalidPlace = JsonNode.Parse(PlaceJson)!.AsObject();
        if (json is null)
            invalidPlace.Remove(field);
        else
            invalidPlace[field] = JsonNode.Parse(json);

        using var http = CreateHttp((_, _) => Task.FromResult(Json(HttpStatusCode.OK,
            SearchJson(PlaceJson + "," + invalidPlace.ToJsonString()))));

        var error = await Assert.ThrowsAsync<PlacesServiceException>(
            () => CreateClient(http).SearchAsync(new PlacesSearchQuery("Минск")));

        Assert.Equal(502, error.StatusCode);
        Assert.Equal("INVALID_PLACES_SERVICE_RESPONSE", error.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_WhenResponseCityDiffersFromSelection_RejectsResponse()
    {
        using var http = CreateHttp((_, _) => Task.FromResult(Json(HttpStatusCode.OK, SearchJson(""))));

        var error = await Assert.ThrowsAsync<PlacesServiceException>(
            () => CreateClient(http).SearchAsync(new PlacesSearchQuery("Минск", CityId: "other-city")));

        Assert.Equal("INVALID_PLACES_SERVICE_RESPONSE", error.ErrorCode);
    }

    [Fact]
    public async Task SearchAsync_WhenCitySelectionHasNoCandidates_RejectsResponse()
    {
        using var http = CreateHttp((_, _) => Task.FromResult(Json(HttpStatusCode.Conflict,
            """{"code":"CITY_SELECTION_REQUIRED","message":"Выберите город.","candidates":[]}""")));

        var error = await Assert.ThrowsAsync<PlacesServiceException>(
            () => CreateClient(http).SearchAsync(new PlacesSearchQuery("Минск")));

        Assert.Equal(502, error.StatusCode);
        Assert.Equal("INVALID_PLACES_SERVICE_RESPONSE", error.ErrorCode);
    }

    [Theory]
    [InlineData(400, "INVALID_PLACE_PARAMETERS", 400, "INVALID_PLACE_PARAMETERS")]
    [InlineData(401, "UNAUTHORIZED", 502, "PLACES_INTEGRATION_AUTH_ERROR")]
    [InlineData(404, "CITY_NOT_FOUND", 404, "CITY_NOT_FOUND")]
    [InlineData(404, "PLACE_NOT_FOUND", 404, "PLACE_NOT_FOUND")]
    [InlineData(413, "REQUEST_TOO_LARGE", 413, "REQUEST_TOO_LARGE")]
    [InlineData(415, "UNSUPPORTED_MEDIA_TYPE", 415, "UNSUPPORTED_MEDIA_TYPE")]
    [InlineData(422, "UNSUPPORTED_PLACE_URL", 422, "UNSUPPORTED_PLACE_URL")]
    [InlineData(422, "PLACE_NOT_IMPORTABLE", 422, "PLACE_NOT_IMPORTABLE")]
    [InlineData(500, "INTERNAL_ERROR", 502, "PLACE_PROVIDER_ERROR")]
    [InlineData(502, "PLACE_PROVIDER_ERROR", 502, "PLACE_PROVIDER_ERROR")]
    [InlineData(503, "PLACE_SERVICE_UNAVAILABLE", 503, "PLACE_SERVICE_UNAVAILABLE")]
    [InlineData(504, "PLACE_REQUEST_TIMEOUT", 504, "PLACE_REQUEST_TIMEOUT")]
    public async Task SendAsync_WhenServiceReturnsError_MapsStatusAndCode(
        int upstreamStatus, string upstreamCode, int expectedStatus, string expectedCode)
    {
        using var http = CreateHttp((_, _) => Task.FromResult(Json((HttpStatusCode)upstreamStatus,
            $$"""{"code":"{{upstreamCode}}","message":"provider diagnostics","candidates":[]}""")));

        var error = await Assert.ThrowsAsync<PlacesServiceException>(() => CreateClient(http).GetCategoriesAsync());

        Assert.Equal(expectedStatus, error.StatusCode);
        Assert.Equal(expectedCode, error.ErrorCode);
        Assert.DoesNotContain("provider diagnostics", error.Message);
    }

    [Fact]
    public async Task GetCategoriesAsync_WhenServiceIsUnreachable_ReturnsUnavailable()
    {
        using var http = CreateHttp((_, _) => throw new HttpRequestException("Connection refused."));

        var error = await Assert.ThrowsAsync<PlacesServiceException>(() => CreateClient(http).GetCategoriesAsync());

        Assert.Equal(503, error.StatusCode);
        Assert.Equal("PLACE_SERVICE_UNAVAILABLE", error.ErrorCode);
    }

    [Fact]
    public async Task GetCategoriesAsync_WhenBodyExceedsTimeout_ReturnsTimeout()
    {
        using var http = CreateHttp((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StalledContent()
        }));
        http.Timeout = TimeSpan.FromMilliseconds(250);

        var error = await Assert.ThrowsAsync<PlacesServiceException>(() => CreateClient(http).GetCategoriesAsync());

        Assert.Equal(504, error.StatusCode);
        Assert.Equal("PLACE_REQUEST_TIMEOUT", error.ErrorCode);
    }

    [Fact]
    public async Task GetCategoriesAsync_WhenCallerCancels_PropagatesCancellation()
    {
        using var http = CreateHttp((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StalledContent()
        }));
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => CreateClient(http).GetCategoriesAsync(cancellation.Token));
    }

    [Fact]
    public void AddPersistence_ConfiguresTypedClientAndDisablesRedirects()
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=GroupTravels_Test",
            ["PythonPlaces:BaseUrl"] = "http://127.0.0.1:8001/",
            ["PythonPlaces:ApiKey"] = ApiKey,
            ["PythonPlaces:TimeoutSeconds"] = "35"
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var provider = new ServiceCollection().AddPersistence(configuration).BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.IsType<PlacesClient>(scope.ServiceProvider.GetRequiredService<IPlacesClient>());
        using var http = provider.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IPlacesClient));
        Assert.Equal(new Uri("http://127.0.0.1:8001/"), http.BaseAddress);
        Assert.Equal(TimeSpan.FromSeconds(35), http.Timeout);

        var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(nameof(IPlacesClient));
        while (handler is DelegatingHandler delegatingHandler)
            handler = delegatingHandler.InnerHandler!;

        Assert.False(Assert.IsType<HttpClientHandler>(handler).AllowAutoRedirect);
    }

    private static string SearchJson(string places) =>
        $$"""{"source":"Geoapify","city":{{CityJson}},"places":[{{places}}],"attributions":[{{AttributionJson}}]}""";

    private static PlacesClient CreateClient(HttpClient http) =>
        new(http, OptionsFactory.Create(new PythonPlacesOptions { ApiKey = ApiKey }));

    private static HttpClient CreateHttp(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
        new(new StubHandler(send)) { BaseAddress = new Uri("http://localhost:8001/") };

    private static HttpResponseMessage Json(HttpStatusCode status, string content) =>
        new(status) { Content = new StringContent(content, Encoding.UTF8, "application/json") };

    private sealed class StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            send(request, ct);
    }

    private sealed class StalledContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new NotSupportedException();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return Stream.Null;
        }
    }
}
