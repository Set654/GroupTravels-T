using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripService.Application.Auth.Interfaces;
using TripService.Infrastructure.Configuration;

namespace TripService.Infrastructure.Authentication;

public sealed class SmsRuSender(HttpClient http, IOptions<SmsRuOptions> options, ILogger<SmsRuSender> logger)
    : ISmsSender
{
    private static readonly Uri SendAddress = new("https://sms.ru/sms/send");
    private readonly SmsRuOptions _options = options.Value;

    public bool IsAvailable => !string.IsNullOrWhiteSpace(_options.ApiId);

    public async Task<bool> SendAsync(string phone, string code, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsAvailable)
            return false;

        var number = phone.TrimStart('+');
        var form = new Dictionary<string, string>
        {
            ["api_id"] = _options.ApiId!.Trim(),
            ["to"] = number,
            ["msg"] = $"Т-Путешествия: код входа {code}",
            ["json"] = "1"
        };

        if (!string.IsNullOrWhiteSpace(_options.Sender))
            form["from"] = _options.Sender.Trim();

        if (_options.TestMode)
            form["test"] = "1";

        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await http.PostAsync(SendAddress, content, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("SMS.RU returned HTTP {StatusCode}.", (int)response.StatusCode);
                return false;
            }

            var result = await response.Content.ReadFromJsonAsync<SendResponse>(ct);
            DeliveryStatus? recipient = null;
            result?.Sms?.TryGetValue(number, out recipient);

            if (result is { Status: "OK", StatusCode: 100 } &&
                recipient is { Status: "OK", StatusCode: 100 })
                return true;

            logger.LogWarning("SMS.RU rejected the send request. Request status {RequestCode}, recipient status {RecipientCode}.",
                result?.StatusCode, recipient?.StatusCode);
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("Could not reach SMS.RU.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("SMS.RU send request timed out.");
        }
        catch (JsonException)
        {
            logger.LogWarning("SMS.RU returned an invalid JSON response.");
        }

        return false;
    }

    private sealed record SendResponse(
        string? Status,
        [property: JsonPropertyName("status_code")] int? StatusCode,
        Dictionary<string, DeliveryStatus>? Sms);

    private sealed record DeliveryStatus(
        string? Status,
        [property: JsonPropertyName("status_code")] int? StatusCode);
}
