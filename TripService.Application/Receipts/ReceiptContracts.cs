namespace TripService.Application.Receipts;

// Internal transport result. Currency is a recognized code or null; no conversion is performed.
public sealed record OcrResult(decimal? SuggestedAmount, string? SuggestedTitle,
    string SuggestedCategory, string? Currency);

public sealed record ReceiptSuggestion(decimal? SuggestedAmount, string? SuggestedTitle,
    string SuggestedCategory, string? Currency);

public interface IReceiptRecognitionClient
{
    Task<OcrResult> RecognizeAsync(Stream image, string mediaType, CancellationToken ct);
}

public sealed class ReceiptRecognitionException(int statusCode, string errorCode,
    string message, Exception? inner = null) : Exception(message, inner)
{
    public int StatusCode { get; } = statusCode;
    public string ErrorCode { get; } = errorCode;

    public static ReceiptRecognitionException UpstreamFailure(string? message = null, Exception? inner = null) =>
        new(502, "OCR_SERVICE_ERROR", message ?? "Не удалось распознать чек. Введите данные вручную.", inner);
}
