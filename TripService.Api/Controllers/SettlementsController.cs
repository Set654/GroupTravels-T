using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TripService.Api.Contracts;
using TripService.Api.Extensions;
using TripService.Application.Expenses;

namespace TripService.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/trips/{tripId:int}/balances/settle")]
public sealed class SettlementsController : ControllerBase
{
    private readonly SettlementService _service;
    public SettlementsController(SettlementService service) => _service = service;

    [HttpPost]
    public async Task<IActionResult> Settle(int tripId, SettleDebtRequest request, CancellationToken ct)
    {
        if (!User.TryGetUserId(out int userId)) return Unauthorized();
        var keys = Request.Headers["Idempotency-Key"];
        string? key = keys.Count == 1 ? keys[0] : null;
        var command = new SettleDebtCommand(request.FromMemberId, request.ToMemberId, request.Amount);
        try
        {
            var result = await _service.SettleAsync(userId, tripId, command, key, ct);
            return result.Status switch
            {
                SettlementStatus.Confirmed => Ok(new { status = "Confirmed", tripId,
                    fromMemberId = command.FromMemberId, toMemberId = command.ToMemberId, amount = command.Amount }),
                SettlementStatus.Forbidden => Error(403, "SETTLEMENT_FORBIDDEN", "Вы не можете подтвердить этот долг."),
                SettlementStatus.NotFound => Error(404, "TRIP_NOT_FOUND", "Поездка или участник не найдены."),
                SettlementStatus.Conflict => Error(409, "SETTLEMENT_CONFLICT", "Долг изменился. Обновите баланс."),
                SettlementStatus.AlreadyConfirmed => Error(409, "SETTLEMENT_ALREADY_CONFIRMED", "Этот перевод уже подтверждён."),
                _ => throw new InvalidOperationException("Неизвестный результат погашения.")
            };
        }
        catch (SettlementValidationException ex)
        {
            return Error(400, ex.Code, ex.Message);
        }
    }

    private IActionResult Error(int status, string code, string title) => Problem(statusCode: status,
        title: title, extensions: new Dictionary<string, object?> { ["code"] = code });
}
