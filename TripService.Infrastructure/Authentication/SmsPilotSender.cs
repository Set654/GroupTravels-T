using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TripService.Application.Auth.Interfaces;
using TripService.Infrastructure.Configuration;

namespace TripService.Infrastructure.Authentication;

public sealed class SmsPilotSender(HttpClient http, IOptions<SmsPilotOptions> options, ILogger<SmsPilotSender> logger)
    : ISmsSender
{
    private static readonly Uri SendAddress = new("https://smspilot.ru/api.php");
    private readonly SmsPilotOptions _options = options.Value;

    public bool IsAvailable => !string.IsNullOrWhiteSpace(_options.ApiKey);

    public async Task<bool> SendAsync(string phone, string code, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsAvailable)
            return false;

        var number = phone.TrimStart('+');
        var form = new Dictionary<string, string>
        {
            ["apikey"] = _options.ApiKey!.Trim(),
            ["to"] = number,
            ["from"] = string.IsNullOrWhiteSpace(_options.Sender) ? "INFORM" : _options.Sender.Trim(),
            ["send"] = $"Код подтверждения: {code}",
            ["format"] = "json"
        };

        if (_options.TestMode)
            form["test"] = "1";

        try
        {
            using var content = new FormUrlEncodedContent(form);
            using var response = await http.PostAsync(SendAddress, content, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("SMSPILOT returned HTTP {StatusCode}.", (int)response.StatusCode);
                return false;
            }

            var result = await response.Content.ReadFromJsonAsync<SendResponse>(ct);
            var message = result?.Send?.FirstOrDefault(item => item?.Phone == number);
            if (result?.Error is null &&
                message is { ServerId: > 0, Status: 0 or 1 or 2, Error: null or 0 })
                return true;

            logger.LogWarning("SMSPILOT rejected the send request. Request error {RequestError}, message status {MessageStatus}, message error {MessageError}.",
                result?.Error?.Code, message?.Status, message?.Error);
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("Could not reach SMSPILOT.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("SMSPILOT send request timed out.");
        }
        catch (JsonException)
        {
            logger.LogWarning("SMSPILOT returned an invalid JSON response.");
        }

        return false;
    }

    private sealed record SendResponse(SentMessage?[]? Send, ProviderError? Error);

    private sealed record SentMessage(
        string? Phone,
        [property: JsonPropertyName("server_id")] long? ServerId,
        int? Status,
        int? Error);

    private sealed record ProviderError(int? Code);
}
