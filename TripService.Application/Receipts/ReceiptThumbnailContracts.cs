namespace TripService.Application.Receipts;

public static class ReceiptThumbnailLimits
{
    public const long MaxFileBytes = ReceiptRecognitionService.MaxFileBytes;
    public const long MaxRequestBytes = ReceiptRecognitionService.MaxRequestBytes;
    public const int MaxExpenseJsonBytes = 64 * 1024;
    public const int MaxImageSide = 10_000;
    public const long MaxImagePixels = 20_000_000;
    public const int MaxThumbnailSide = 800;
    public const int MaxThumbnailBytes = 256 * 1024;
}

public interface IReceiptThumbnailGenerator
{
    Task<byte[]> GenerateAsync(Stream image, CancellationToken ct);
}

public sealed class ReceiptThumbnailException(int statusCode, string errorCode, string message)
    : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string ErrorCode { get; } = errorCode;

    public static ReceiptThumbnailException InvalidFile() =>
        new(400, "INVALID_RECEIPT_FILE", "Не удалось прочитать изображение чека.");

    public static ReceiptThumbnailException TooLarge() =>
        new(413, "RECEIPT_TOO_LARGE", "Изображение чека превышает допустимый размер.");

    public static ReceiptThumbnailException UnsupportedType() =>
        new(415, "UNSUPPORTED_RECEIPT_TYPE", "Поддерживаются только JPEG и PNG.");

    public static ReceiptThumbnailException GenerationFailed() =>
        new(500, "RECEIPT_THUMBNAIL_ERROR", "Не удалось сформировать миниатюру чека. Расход не создан.");
}
