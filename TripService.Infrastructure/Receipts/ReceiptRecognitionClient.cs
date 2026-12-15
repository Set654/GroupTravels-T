using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TripService.Application.Receipts;
using TripService.Infrastructure.Configuration;

namespace TripService.Infrastructure.Receipts;

public sealed class ReceiptRecognitionClient(HttpClient http, IOptions<PythonOcrOptions> options)
    : IReceiptRecognitionClient
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        NumberHandling = JsonNumberHandling.Strict,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public async Task<OcrResult> RecognizeAsync(Stream image, string mediaType, CancellationToken ct)
    {
        var settings = options.Value;
        if (!Uri.TryCreate(settings.BaseUrl, UriKind.Absolute, out var address) ||
            address.Scheme is not ("http" or "https") || string.IsNullOrEmpty(address.Host) ||
            address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0 ||
            settings.ApiKey is not { Length: >= 32 and <= 256 } || settings.ApiKey.Any(c => c < '!' || c > '~') ||
            settings.TimeoutSeconds is < 1 or > 60)
            throw ReceiptRecognitionException.UpstreamFailure("Сервис распознавания не настроен. Введите данные вручную.");

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(settings.TimeoutSeconds));
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(address, "/internal/ocr/recognize"));
        request.Headers.Add("X-Internal-Api-Key", settings.ApiKey);
        using var form = new MultipartFormDataContent();
        var content = new StreamContent(image);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        form.Add(content, "file", mediaType == "image/png" ? "receipt.png" : "receipt.jpg");
        request.Content = form;
        try
        {
            // ResponseContentRead buffers under HttpClient.MaxResponseContentBufferSize and
            // uses the same cancellation budget for upload, headers and response body.
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, budget.Token);
            if (response.StatusCode == HttpStatusCode.OK)
                return await response.Content.ReadFromJsonAsync<OcrResult>(JsonOptions, budget.Token)
                    ?? throw ReceiptRecognitionException.UpstreamFailure();

            var error = await response.Content.ReadFromJsonAsync<OcrError>(JsonOptions, budget.Token);
            throw MapError((int)response.StatusCode, error?.Code);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw ReceiptRecognitionException.UpstreamFailure("Сервис распознавания не ответил вовремя. Введите данные вручную.", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException or NotSupportedException)
        {
            throw ReceiptRecognitionException.UpstreamFailure(inner: ex);
        }
    }

    private static ReceiptRecognitionException MapError(int status, string? code) => (status, code) switch
    {
        (400, "INVALID_RECEIPT_FILE") => new(400, code, "Не удалось прочитать изображение чека."),
        (413, "RECEIPT_TOO_LARGE") => new(413, code, "Изображение чека превышает допустимые ограничения."),
        (415, "UNSUPPORTED_RECEIPT_TYPE") => new(415, code, "Поддерживаются только JPEG и PNG."),
        (422, "OCR_UNSUPPORTED_CURRENCY") => ReceiptRecognitionException.UpstreamFailure("Поддерживаются только чеки в рублях. Введите данные вручную."),
        (422, "RECEIPT_NOT_RECOGNIZED") => ReceiptRecognitionException.UpstreamFailure(),
        (503, "OCR_SERVICE_UNAVAILABLE") => ReceiptRecognitionException.UpstreamFailure("Сервис распознавания временно недоступен. Введите данные вручную."),
        (504, "OCR_TIMEOUT") => ReceiptRecognitionException.UpstreamFailure("Сервис распознавания не ответил вовремя. Введите данные вручную."),
        (401, "UNAUTHORIZED") => ReceiptRecognitionException.UpstreamFailure(),
        _ => ReceiptRecognitionException.UpstreamFailure()
    };

    private sealed record OcrError(string Code, string Message);
}
