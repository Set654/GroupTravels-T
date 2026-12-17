using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Contracts;
using TripService.Api.Extensions;
using TripService.Application.Expenses;
using TripService.Application.Receipts;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/trips/{tripId:int}/expenses")]
public sealed class ExpensesController : ControllerBase
{
    private static readonly JsonSerializerOptions ExpenseJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly ExpenseService _service;
    public ExpensesController(ExpenseService service) => _service = service;

    [HttpGet]
    public async Task<IActionResult> GetAll(int tripId, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        var expenses = await _service.ListAsync(userId, tripId, ct);
        return expenses is null ? TripNotFound() : Ok(new { expenses });
    }

    [HttpPost]
    [Consumes("application/json")]
    public async Task<IActionResult> Create(int tripId, [FromBody] CreateExpenseRequest request, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        return await CreateCore(userId, tripId, request, null, ct);
    }

    [HttpPost]
    [ApiExplorerSettings(IgnoreApi = true)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(ReceiptThumbnailLimits.MaxRequestBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ReceiptThumbnailLimits.MaxRequestBytes,
        ValueLengthLimit = ReceiptThumbnailLimits.MaxExpenseJsonBytes, ValueCountLimit = 2)]
    public async Task<IActionResult> CreateWithReceipt(int tripId, [FromForm(Name = "expense")] string? expense,
        [FromForm(Name = "file")] IFormFile? file, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        Response.Headers.CacheControl = "no-store";

        if (file is null || file.Name != "file" || Request.Form.Files.Count != 1)
            return Error(400, "INVALID_RECEIPT_FILE", "Передайте один файл в поле file.");
        if (file.Length == 0)
            return Error(400, "INVALID_RECEIPT_FILE", "Выберите фотографию чека.");
        if (file.Length > ReceiptThumbnailLimits.MaxFileBytes)
            return Error(413, "RECEIPT_TOO_LARGE", "Размер фотографии не должен превышать 10 МиБ.");
        if (Request.Form.Count != 1 || Request.Form.Keys.Single() != "expense" ||
            Request.Form["expense"].Count != 1 || string.IsNullOrWhiteSpace(expense) ||
            Encoding.UTF8.GetByteCount(expense) > ReceiptThumbnailLimits.MaxExpenseJsonBytes)
            return Error(400, "INVALID_EXPENSE_DATA", "Передайте данные расхода в JSON-поле expense.");

        CreateExpenseRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<CreateExpenseRequest>(expense, ExpenseJsonOptions);
        }
        catch (JsonException)
        {
            return Error(400, "INVALID_EXPENSE_DATA", "Проверьте данные расхода.");
        }
        if (request is null)
            return Error(400, "INVALID_EXPENSE_DATA", "Проверьте данные расхода.");

        await using var stream = file.OpenReadStream();
        return await CreateCore(userId, tripId, request, stream, ct);
    }

    [HttpGet("{expenseId:int}/receipt")]
    public async Task<IActionResult> GetReceipt(int tripId, int expenseId, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        var thumbnail = await _service.GetReceiptThumbnailAsync(userId, tripId, expenseId, ct);
        // Same status/code for a missing expense, missing image, wrong trip or insufficient access.
        return thumbnail is null
            ? Error(404, "RECEIPT_NOT_FOUND", "Миниатюра чека не найдена.")
            : File(thumbnail, "image/jpeg");
    }

    private async Task<IActionResult> CreateCore(int userId, int tripId, CreateExpenseRequest request,
        Stream? receiptImage, CancellationToken ct)
    {
        try
        {
            var splits = request.Splits?.Select(s => s is null
                ? throw new ExpenseValidationException("INVALID_EXPENSE_SPLITS", "Доля не может быть null.")
                : new ExpenseShare(s.MemberId, s.ShareAmount)).ToArray();
            var command = new CreateExpenseCommand(request.PaidByMemberId, request.Title, request.Category,
                request.TotalAmount, splits, request.SplitMode, request.MemberIds);
            var id = await _service.CreateAsync(userId, tripId, command, ct, receiptImage);
            return id is null ? TripNotFound() : StatusCode(201, new { expenseId = id.Value });
        }
        catch (ReceiptThumbnailException ex)
        {
            return Error(ex.StatusCode, ex.ErrorCode, ex.Message);
        }
        catch (ExpenseValidationException ex)
        {
            return Error(400, ex.Code, ex.Message);
        }
        catch (UnauthorizedAccessException)
        {
            return TripNotFound();
        }
        catch (ArgumentException)
        {
            return Error(400, "INVALID_EXPENSE_DATA", "Проверьте данные расхода.");
        }
    }

    private IActionResult TripNotFound() => Error(404, "TRIP_NOT_FOUND", "Поездка не найдена.");

    private IActionResult Error(int status, string code, string title) => Problem(statusCode: status,
        title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
