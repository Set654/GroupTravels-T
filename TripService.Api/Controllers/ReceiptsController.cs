using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Extensions;
using TripService.Application.Receipts;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/expenses/recognize")]
public sealed class ReceiptsController(ReceiptRecognitionService service) : ControllerBase
{
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ReceiptRecognitionService.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ReceiptRecognitionService.MaxRequestBytes)]
    public async Task<IActionResult> Recognize([FromQuery] int tripId, [FromForm] IFormFile? file,
        CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        if (tripId <= 0)
            return Error(400, "INVALID_RECEIPT_FILE", "Укажите tripId поездки.");
        if (file is null || Request.Form.Files.Count != 1 || Request.Form.Count != 0)
            return Error(400, "INVALID_RECEIPT_FILE", "Передайте один файл в поле file.");
        if (file.Length > ReceiptRecognitionService.MaxFileBytes)
            return Error(413, "RECEIPT_TOO_LARGE", "Размер фотографии не должен превышать 10 МиБ.");
        await using var stream = file.OpenReadStream();
        try
        {
            var suggestion = await service.RecognizeAsync(userId, tripId, stream, ct);
            return suggestion is null ? Error(404, "TRIP_NOT_FOUND", "Поездка не найдена.") : Ok(suggestion);
        }
        catch (ReceiptRecognitionException ex)
        {
            return Error(ex.StatusCode, ex.ErrorCode, ex.Message);
        }
    }

    private IActionResult Error(int status, string code, string title) => Problem(statusCode: status,
        title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
