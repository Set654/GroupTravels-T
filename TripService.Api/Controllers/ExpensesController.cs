using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Contracts;
using TripService.Api.Extensions;
using TripService.Application.Expenses;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/trips/{tripId:int}/expenses")]
public sealed class ExpensesController : ControllerBase
{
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
    public async Task<IActionResult> Create(int tripId, [FromBody] CreateExpenseRequest request, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        try
        {
            var splits = request.Splits?.Select(s => s is null
                ? throw new ExpenseValidationException("INVALID_EXPENSE_SPLITS", "Доля не может быть null.")
                : new ExpenseShare(s.MemberId, s.ShareAmount)).ToArray();
            var command = new CreateExpenseCommand(request.PaidByMemberId, request.Title, request.Category,
                request.TotalAmount, splits, request.SplitMode, request.MemberIds);
            var id = await _service.CreateAsync(userId, tripId, command, ct);
            return id is null ? TripNotFound() : StatusCode(201, new { expenseId = id.Value });
        }
        catch (ExpenseValidationException ex)
        {
            return Problem(statusCode: 400, title: ex.Message,
                extensions: new Dictionary<string, object?> { ["code"] = ex.Code });
        }
        catch (UnauthorizedAccessException)
        {
            return TripNotFound();
        }
        catch (ArgumentException)
        {
            return Problem(statusCode: 400, title: "Проверьте данные расхода.",
                extensions: new Dictionary<string, object?> { ["code"] = "INVALID_EXPENSE_DATA" });
        }
    }

    private IActionResult TripNotFound() => Problem(statusCode: 404, title: "Поездка не найдена.",
        extensions: new Dictionary<string, object?> { ["code"] = "TRIP_NOT_FOUND" });
}
