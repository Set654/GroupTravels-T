using TripService.Application.Receipts;
using TripService.Application.Trips;

namespace TripService.Application.Tests;

public sealed class ReceiptRecognitionServiceTests
{
    private static MemoryStream Jpeg() => new(new byte[] { 255, 216, 255, 1, 2, 3 });
    private static MemoryStream Png() => new(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

    [Fact]
    public async Task DeniedTrip_DoesNotCallOcr()
    {
        var client = new Client(new(10m, "Кафе", "Food", "RUB"));
        var service = new ReceiptRecognitionService(new Trips(false), client);
        using var image = Jpeg();
        Assert.Null(await service.RecognizeAsync(1, 3, image, default));
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task ValidRubReceipt_ProducesFourPublicFields()
    {
        var client = new Client(new(3450.00m, " Кафе ", "Food", "RUB"));
        var service = new ReceiptRecognitionService(new Trips(true), client);
        using var image = Jpeg();
        Assert.Equal(new ReceiptSuggestion(3450m, "Кафе", "Food", "RUB"), await service.RecognizeAsync(1, 3, image, default));
        Assert.Equal("image/jpeg", client.MediaType);
        Assert.Equal(1, client.Calls);
    }

    [Fact]
    public async Task UnknownCurrencyAndAmount_PreservePartialTitle()
    {
        var client = new Client(new(null, "Магазин", "Other", null));
        var service = new ReceiptRecognitionService(new Trips(true), client);
        using var image = Png();
        Assert.Equal(new ReceiptSuggestion(null, "Магазин", "Other", null), await service.RecognizeAsync(1, 3, image, default));
        Assert.Equal("image/png", client.MediaType);
    }

    [Fact]
    public async Task UnknownTitle_PreservesAmount()
    {
        var service = new ReceiptRecognitionService(new Trips(true), new Client(new(174m, null, "Other", "RUB")));
        using var image = Jpeg();
        Assert.Equal(new ReceiptSuggestion(174m, null, "Other", "RUB"), await service.RecognizeAsync(1, 3, image, default));
    }

    [Theory]
    [InlineData("413.70", "Кафе", null)]
    [InlineData("12.50", "Кафе", "USD")]
    [InlineData("12.50", null, "EUR")]
    [InlineData("413.70", null, null)]
    [InlineData(null, "Магазин", "USD")]
    public async Task ValidCurrencyAndAmountCombinations_ArePreserved(string? amount, string? title, string? currency)
    {
        decimal? value = amount is null ? null : decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        var service = new ReceiptRecognitionService(new Trips(true), new Client(new(value, title, "Food", currency)));
        using var image = Jpeg();
        Assert.Equal(new ReceiptSuggestion(value, title, "Food", currency),
            await service.RecognizeAsync(1, 3, image, default));
    }

    [Theory]
    [InlineData("0", "Кафе", "Food", "RUB")]
    [InlineData("-1", "Кафе", "Food", "RUB")]
    [InlineData("1.001", "Кафе", "Food", "RUB")]
    [InlineData("10000000000000000", "Кафе", "Food", "RUB")]
    [InlineData("10", "Кафе", "Food", "")]
    [InlineData("10", "Кафе", "Food", "usd")]
    [InlineData("10", "Кафе", "Food", "US")]
    [InlineData("10", "Кафе", "Food", "USDD")]
    [InlineData("10", "Кафе", "Food", "U1D")]
    [InlineData("10", "Кафе", "Food", "U D")]
    [InlineData("10", "Кафе", "Food", "РУБ")]
    [InlineData("10", "Кафе", "food", "RUB")]
    [InlineData("10", "Кафе", null, "RUB")]
    [InlineData(null, null, "Other", null)]
    [InlineData(null, null, "Food", null)]
    [InlineData(null, null, "Transport", "USD")]
    [InlineData(null, null, "House", "RUB")]
    [InlineData(null, null, "Leisure", "EUR")]
    [InlineData(null, "  ", "Food", "RUB")]
    public async Task InvalidUpstreamData_IsRejected(string? amount, string? title, string? category, string? currency)
    {
        decimal? value = amount is null ? null : decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);
        var service = new ReceiptRecognitionService(new Trips(true), new Client(new(value, title, category!, currency)));
        using var image = Jpeg();
        var error = await Assert.ThrowsAsync<ReceiptRecognitionException>(() => service.RecognizeAsync(1, 3, image, default));
        Assert.Equal(502, error.StatusCode);
        Assert.Equal("OCR_SERVICE_ERROR", error.ErrorCode);
    }

    [Fact]
    public void PublicSuggestion_SerializesUnknownCurrencyExplicitly()
    {
        var suggestion = new ReceiptSuggestion(413.70m, "Кафе", "Food", null);
        var json = System.Text.Json.JsonSerializer.Serialize(suggestion,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        using var document = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(413.70m, document.RootElement.GetProperty("suggestedAmount").GetDecimal());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, document.RootElement.GetProperty("currency").ValueKind);
    }

    [Fact]
    public async Task ExcessiveTitle_IsRejected()
    {
        var service = new ReceiptRecognitionService(new Trips(true), new Client(new(10m, new string('a', 501), "Food", "RUB")));
        using var image = Jpeg();
        Assert.Equal(502, (await Assert.ThrowsAsync<ReceiptRecognitionException>(() => service.RecognizeAsync(1, 3, image, default))).StatusCode);
    }

    [Theory]
    [InlineData(0, 400, "INVALID_RECEIPT_FILE")]
    [InlineData(4, 415, "UNSUPPORTED_RECEIPT_TYPE")]
    [InlineData(10485761, 413, "RECEIPT_TOO_LARGE")]
    public async Task InvalidFile_DoesNotCallOcr(int length, int status, string code)
    {
        var client = new Client(new(10m, "Кафе", "Food", "RUB"));
        var service = new ReceiptRecognitionService(new Trips(true), client);
        using var image = new MemoryStream(new byte[length]);
        var error = await Assert.ThrowsAsync<ReceiptRecognitionException>(() => service.RecognizeAsync(1, 3, image, default));
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(code, error.ErrorCode);
        Assert.Equal(0, client.Calls);
    }

    [Fact]
    public async Task ExactlyTenMiB_IsForwardedForDecoding()
    {
        var client = new Client(new(10m, "Кафе", "Food", "RUB"));
        var service = new ReceiptRecognitionService(new Trips(true), client);
        var bytes = new byte[10485760];
        bytes[0] = 255; bytes[1] = 216; bytes[2] = 255;
        using var image = new MemoryStream(bytes);
        Assert.NotNull(await service.RecognizeAsync(1, 3, image, default));
        Assert.Equal(1, client.Calls);
    }

    private sealed class Client(OcrResult result) : IReceiptRecognitionClient
    {
        public int Calls { get; private set; }
        public string? MediaType { get; private set; }
        public Task<OcrResult> RecognizeAsync(Stream image, string mediaType, CancellationToken ct)
        {
            Assert.Equal(0L, image.Position);
            Calls++;
            MediaType = mediaType;
            return Task.FromResult(result);
        }
    }

    private sealed class Trips(bool allowed) : ITripRepository
    {
        public Task<TripAccess?> GetAccessAsync(int userId, int tripId, CancellationToken ct) => Task.FromResult<TripAccess?>(allowed ? new(tripId, 1, "Owner") : null);
        public Task<int> CreateAsync(int userId, string name, DateOnly start, DateOnly end, string? coverUrl, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<TripInfo>> ListAsync(int userId, DateOnly today, CancellationToken ct) => throw new NotSupportedException();
        public Task<TripInfo?> GetAsync(int userId, int tripId, DateOnly today, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<MemberInfo>> GetMembersAsync(int tripId, CancellationToken ct) => throw new NotSupportedException();
        public Task<MemberInfo> AddVirtualAsync(int userId, int tripId, string virtualName, CancellationToken ct) => throw new NotSupportedException();
        public Task<InviteResult> InviteAsync(int userId, int tripId, string? email, string? phone, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyList<InvitationInfo>> GetInvitationsAsync(int userId, CancellationToken ct) => throw new NotSupportedException();
        public Task<RespondInvitationStatus> RespondToInviteAsync(int userId, int tripId, int memberId, string status, CancellationToken ct) => throw new NotSupportedException();
    }
}
