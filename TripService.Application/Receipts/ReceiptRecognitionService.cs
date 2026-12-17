using TripService.Application.Expenses;
using TripService.Application.Trips;

namespace TripService.Application.Receipts;

public sealed class ReceiptRecognitionService(ITripRepository trips, IReceiptRecognitionClient client)
{
    public const long MaxFileBytes = 10 * 1024 * 1024;
    public const long MaxRequestBytes = 11 * 1024 * 1024;

    public async Task<ReceiptSuggestion?> RecognizeAsync(int userId, int tripId, Stream image,
        CancellationToken ct)
    {
        if (await trips.GetAccessAsync(userId, tripId, ct) is null) return null;

        if (!image.CanSeek || image.Length == 0)
            throw new ReceiptRecognitionException(400, "INVALID_RECEIPT_FILE", "Выберите фотографию чека.");
        if (image.Length > MaxFileBytes)
            throw new ReceiptRecognitionException(413, "RECEIPT_TOO_LARGE", "Размер фотографии не должен превышать 10 МиБ.");

        image.Position = 0;
        byte[] prefix = new byte[8];
        int read = await image.ReadAtLeastAsync(prefix, prefix.Length, false, ct);
        string? mediaType = read >= 3 && prefix[0] == 255 && prefix[1] == 216 && prefix[2] == 255
            ? "image/jpeg"
            : read == 8 && prefix.SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })
                ? "image/png" : null;
        if (mediaType is null)
            throw new ReceiptRecognitionException(415, "UNSUPPORTED_RECEIPT_TYPE", "Поддерживаются только JPEG и PNG.");

        // Python owns full decoding, pre-decode pixel limits and model concurrency.
        image.Position = 0;
        var result = await client.RecognizeAsync(image, mediaType, ct);
        if (result is null || !IsValidCurrency(result.Currency) ||
            result.SuggestedCategory is not ("Food" or "Transport" or "House" or "Leisure" or "Other") ||
            result.SuggestedTitle is { Length: > 500 })
            throw ReceiptRecognitionException.UpstreamFailure();

        if (result.SuggestedAmount is decimal amount)
        {
            try { ExpenseSplitCalculator.ValidateTotalAmount(amount); }
            catch (ExpenseValidationException ex) { throw ReceiptRecognitionException.UpstreamFailure(inner: ex); }
        }
        var title = string.IsNullOrWhiteSpace(result.SuggestedTitle) ? null : result.SuggestedTitle.Trim();
        if (title is null && result.SuggestedAmount is null)
            throw ReceiptRecognitionException.UpstreamFailure();

        return new ReceiptSuggestion(result.SuggestedAmount, title, result.SuggestedCategory, result.Currency);
    }

    private static bool IsValidCurrency(string? currency) =>
        currency is null || (currency.Length == 3 && currency.All(c => c is >= 'A' and <= 'Z'));
}
