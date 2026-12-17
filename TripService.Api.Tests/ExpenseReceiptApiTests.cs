using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripService.Api.Controllers;
using TripService.Api.OpenApi;
using TripService.Application.Expenses;
using TripService.Application.Receipts;
using TripService.Application.Trips;

namespace TripService.Api.Tests;

public sealed class ExpenseReceiptApiTests
{
    private const string Path = "/api/trips/3/expenses";
    private const string ExpenseJson = """{"paidByMemberId":1,"title":"Кафе","category":"Food","totalAmount":100,"splitMode":"Equal","memberIds":[1]}""";

    [Fact]
    public async Task LegacyJsonPost_StillReturns201()
    {
        var expenses = new Expenses();
        await using var app = await StartApp(expenses);
        using var client = Client(app);
        using var response = await client.PostAsync(Path, new StringContent(ExpenseJson, Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(1, expenses.Creates);
        Assert.Null(expenses.Thumbnail);
    }

    [Fact]
    public async Task MultipartPost_Returns201AndAuthorizedReceipt()
    {
        var expenses = new Expenses();
        await using var app = await StartApp(expenses);
        using var client = Client(app);
        using var form = Form();
        using var response = await client.PostAsync(Path, form);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(42, payload.RootElement.GetProperty("expenseId").GetInt32());

        using var list = JsonDocument.Parse(await client.GetStringAsync(Path));
        string? receiptUrl = list.RootElement.GetProperty("expenses")[0].GetProperty("receiptThumbnailUrl").GetString();
        Assert.Equal(Path + "/42/receipt", receiptUrl);

        using var image = await client.GetAsync(receiptUrl);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/jpeg", image.Content.Headers.ContentType?.MediaType);
        Assert.True(image.Headers.CacheControl?.NoStore == true);
        Assert.Equal(expenses.Thumbnail, await image.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task MalformedExpenseJson_IsRejectedWithoutWrite()
    {
        var expenses = new Expenses();
        await using var app = await StartApp(expenses);
        using var client = Client(app);
        using var form = Form("{");
        using var response = await client.PostAsync(Path, form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, expenses.Creates);
    }

    [Fact]
    public async Task MissingFile_IsRejectedWithoutWrite()
    {
        var expenses = new Expenses();
        await using var app = await StartApp(expenses);
        using var client = Client(app);
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(ExpenseJson), "expense");
        using var response = await client.PostAsync(Path, form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, expenses.Creates);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DuplicateMultipartPart_IsRejectedWithoutWrite(bool duplicateFile)
    {
        var expenses = new Expenses();
        await using var app = await StartApp(expenses);
        using var client = Client(app);
        using var form = Form();
        if (duplicateFile)
            form.Add(new ByteArrayContent(new byte[] { 255, 216, 255, 1 }), "file", "other.jpg");
        else
            form.Add(new StringContent(ExpenseJson), "expense");
        using var response = await client.PostAsync(Path, form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, expenses.Creates);
    }

    [Fact]
    public async Task ThumbnailFailure_IsReturnedWithoutWrite()
    {
        var expenses = new Expenses();
        await using var app = await StartApp(expenses, rejectImage: true);
        using var client = Client(app);
        using var form = Form();
        using var response = await client.PostAsync(Path, form);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("INVALID_RECEIPT_FILE", error.RootElement.GetProperty("code").GetString());
        Assert.Equal(0, expenses.Creates);
    }

    [Fact]
    public async Task ReceiptWithoutJwt_Returns401()
    {
        var expenses = new Expenses();
        await using var app = await StartApp(expenses);
        using var client = app.GetTestClient();
        using var response = await client.GetAsync(Path + "/42/receipt");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task MissingReceipt_Returns404()
    {
        var expenses = new Expenses();
        await using var app = await StartApp(expenses);
        using var client = Client(app);
        using var response = await client.GetAsync(Path + "/42/receipt");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task OpenApi_DescribesBothPostContentTypes()
    {
        await using var app = await StartApp(new Expenses());
        using var client = Client(app);
        using var doc = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var content = doc.RootElement.GetProperty("paths").GetProperty("/api/trips/{tripId}/expenses")
            .GetProperty("post").GetProperty("requestBody").GetProperty("content");
        Assert.True(content.TryGetProperty("application/json", out _));
        Assert.True(content.TryGetProperty("multipart/form-data", out _));
    }

    private static MultipartFormDataContent Form(string json = ExpenseJson)
    {
        var form = new MultipartFormDataContent();
        form.Add(new StringContent(json), "expense");
        var image = new ByteArrayContent(new byte[] { 255, 216, 255, 1, 2, 3 });
        image.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(image, "file", "receipt.jpg");
        return form;
    }

    private static HttpClient Client(WebApplication app)
    {
        var client = app.GetTestClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "test");
        return client;
    }

    private static async Task<WebApplication> StartApp(Expenses expenses, bool rejectImage = false)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddControllers().AddApplicationPart(typeof(ExpensesController).Assembly);
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, TestAuth>("Test", _ => { });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<IExpenseRepository>(expenses);
        builder.Services.AddSingleton<ITripRepository>(new Trips());
        builder.Services.AddSingleton<IReceiptThumbnailGenerator>(new Thumbnails(rejectImage));
        builder.Services.AddScoped<ExpenseService>();
        builder.Services.AddOpenApi(options => options.AddOperationTransformer<ExpenseMultipartOperationTransformer>());
        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapOpenApi();
        await app.StartAsync();
        return app;
    }

    public sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (Request.Headers.Authorization.ToString() != "Bearer test")
                return Task.FromResult(AuthenticateResult.NoResult());
            var identity = new ClaimsIdentity(new[] { new Claim("sub", "1") }, Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }
    }

    private sealed class Thumbnails(bool rejectImage) : IReceiptThumbnailGenerator
    {
        public Task<byte[]> GenerateAsync(Stream image, CancellationToken ct) =>
            rejectImage ? throw ReceiptThumbnailException.InvalidFile() :
                Task.FromResult(new byte[] { 255, 216, 255, 42 });
    }

    private sealed class Expenses : IExpenseRepository
    {
        public int Creates { get; private set; }
        public byte[]? Thumbnail { get; private set; }

        public Task<int> CreateAsync(int userId, int tripId, int payerMemberId, string title,
            string category, decimal totalAmount, IReadOnlyList<ExpenseShare> splits, CancellationToken ct,
            byte[]? receiptThumbnail = null)
        {
            Creates++;
            Thumbnail = receiptThumbnail;
            return Task.FromResult(42);
        }
        public Task<byte[]?> GetReceiptThumbnailAsync(int userId, int tripId, int expenseId, CancellationToken ct) =>
            Task.FromResult(userId == 1 && tripId == 3 && expenseId == 42 ? Thumbnail : null);
        public Task<IReadOnlyList<ExpenseItem>> ListAsync(int tripId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<ExpenseItem>>(new[] { new ExpenseItem(42, 3, 1, "Кафе", "Food",
                100m, DateTime.UtcNow, new[] { new ExpenseShare(1, 100m) }, Thumbnail is not null) });
        public Task<BalanceSource> GetBalanceSourceAsync(int tripId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class Trips : ITripRepository
    {
        public Task<TripAccess?> GetAccessAsync(int userId, int tripId, CancellationToken ct) =>
            Task.FromResult<TripAccess?>(userId == 1 && tripId == 3 ? new(3, 1, "Owner") : null);
        public Task<IReadOnlyList<MemberInfo>> GetMembersAsync(int tripId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<MemberInfo>>(new[] { new MemberInfo(1, 1, "Иван", false, "Owner", "Accepted", null) });
        public Task<int> CreateAsync(int userId, string name, DateOnly start, DateOnly end, string? coverUrl, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<TripInfo>> ListAsync(int userId, DateOnly today, CancellationToken ct) => throw new NotSupportedException();
        public Task<TripInfo?> GetAsync(int userId, int tripId, DateOnly today, CancellationToken ct) => throw new NotSupportedException();
        public Task<MemberInfo> AddVirtualAsync(int userId, int tripId, string virtualName, CancellationToken ct) => throw new NotSupportedException();
        public Task<InviteResult> InviteAsync(int userId, int tripId, string? email, string? phone, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<InvitationInfo>> GetInvitationsAsync(int userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<RespondInvitationStatus> RespondToInviteAsync(int userId, int tripId, int memberId, string status, CancellationToken ct) => throw new NotSupportedException();
    }
}
