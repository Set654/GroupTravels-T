using TripService.Application.Expenses;
using TripService.Application.Receipts;
using TripService.Application.Trips;

namespace TripService.Application.Tests;

public sealed class ExpenseReceiptTests
{
    private static CreateExpenseCommand Command(decimal amount = 100m) =>
        new(1, "Кафе", "Food", amount, null, "Equal", new[] { 1 });

    [Fact]
    public async Task JsonExpense_DoesNotGenerateThumbnail()
    {
        var repo = new Expenses();
        var thumbnails = new Thumbnails();
        var service = new ExpenseService(repo, new Trips(true), thumbnails);
        Assert.Equal(42, await service.CreateAsync(1, 3, Command(), default));
        Assert.Equal(1, repo.Creates);
        Assert.Equal(0, thumbnails.Calls);
        Assert.Null(repo.Thumbnail);
    }

    [Fact]
    public async Task ConfirmedExpense_PassesOnlyGeneratedThumbnailToRepository()
    {
        var repo = new Expenses();
        var thumbnails = new Thumbnails();
        var service = new ExpenseService(repo, new Trips(true), thumbnails);
        using var original = new MemoryStream(new byte[100]);
        Assert.Equal(42, await service.CreateAsync(1, 3, Command(), default, original));
        Assert.Equal(1, thumbnails.Calls);
        Assert.Equal(1, repo.Creates);
        Assert.Equal(thumbnails.Result, repo.Thumbnail);
    }

    [Fact]
    public async Task DeniedTrip_DoesNotDecodeOrWrite()
    {
        var repo = new Expenses();
        var thumbnails = new Thumbnails();
        var service = new ExpenseService(repo, new Trips(false), thumbnails);
        using var original = new MemoryStream(new byte[100]);
        Assert.Null(await service.CreateAsync(1, 3, Command(), default, original));
        Assert.Equal(0, thumbnails.Calls);
        Assert.Equal(0, repo.Creates);
    }

    [Fact]
    public async Task InvalidExpense_DoesNotDecodeOrWrite()
    {
        var repo = new Expenses();
        var thumbnails = new Thumbnails();
        var service = new ExpenseService(repo, new Trips(true), thumbnails);
        using var original = new MemoryStream(new byte[100]);
        await Assert.ThrowsAsync<ExpenseValidationException>(() =>
            service.CreateAsync(1, 3, Command(0), default, original));
        Assert.Equal(0, thumbnails.Calls);
        Assert.Equal(0, repo.Creates);
    }

    [Theory]
    [InlineData(400, "INVALID_RECEIPT_FILE")]
    [InlineData(413, "RECEIPT_TOO_LARGE")]
    [InlineData(415, "UNSUPPORTED_RECEIPT_TYPE")]
    [InlineData(500, "RECEIPT_THUMBNAIL_ERROR")]
    public async Task ThumbnailFailure_DoesNotWrite(int status, string code)
    {
        var repo = new Expenses();
        var thumbnails = new Thumbnails(new ReceiptThumbnailException(status, code, "test"));
        var service = new ExpenseService(repo, new Trips(true), thumbnails);
        using var original = new MemoryStream(new byte[100]);
        var error = await Assert.ThrowsAsync<ReceiptThumbnailException>(() =>
            service.CreateAsync(1, 3, Command(), default, original));
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(code, error.ErrorCode);
        Assert.Equal(0, repo.Creates);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExpenseItem_ExposesOnlyNullableReceiptUrl(bool hasThumbnail)
    {
        var expense = new ExpenseItem(42, 3, 1, "Кафе", "Food", 100m, DateTime.UtcNow, [], hasThumbnail);
        using var json = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(expense,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)));
        Assert.False(json.RootElement.TryGetProperty("hasReceiptThumbnail", out _));
        Assert.Equal(hasThumbnail ? "/api/trips/3/expenses/42/receipt" : null,
            json.RootElement.GetProperty("receiptThumbnailUrl").GetString());
    }

    private sealed class Thumbnails(ReceiptThumbnailException? error = null) : IReceiptThumbnailGenerator
    {
        public byte[] Result { get; } = [255, 216, 255, 1];
        public int Calls { get; private set; }

        public Task<byte[]> GenerateAsync(Stream image, CancellationToken ct)
        {
            Calls++;
            if (error is not null) throw error;
            return Task.FromResult(Result);
        }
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
            throw new NotSupportedException();

        public Task<IReadOnlyList<ExpenseItem>> ListAsync(int tripId, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<BalanceSource> GetBalanceSourceAsync(int tripId, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class Trips(bool allowed) : ITripRepository
    {
        public Task<TripAccess?> GetAccessAsync(int userId, int tripId, CancellationToken ct) =>
            Task.FromResult<TripAccess?>(allowed ? new(tripId, 1, "Owner") : null);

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
