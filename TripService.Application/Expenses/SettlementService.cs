using TripService.Application.Trips;

namespace TripService.Application.Expenses;

public sealed class SettlementValidationException : ArgumentException
{
    public string Code { get; }
    public SettlementValidationException(string code, string message) : base(message) => Code = code;
}

public sealed class SettlementService
{
    private readonly ISettlementRepository _settlements;
    private readonly ITripRepository _trips;

    public SettlementService(ISettlementRepository settlements, ITripRepository trips)
    {
        _settlements = settlements;
        _trips = trips;
    }

    public async Task<SettlementResult> SettleAsync(int userId, int tripId,
        SettleDebtCommand command, string? idempotencyKey, CancellationToken ct)
    {
        if (await _trips.GetAccessAsync(userId, tripId, ct) is null)
            return new SettlementResult(SettlementStatus.NotFound);

        if (string.IsNullOrEmpty(idempotencyKey) || idempotencyKey.Length > 128 ||
            idempotencyKey.Any(c => c < '!' || c > '~' || c == ','))
            throw new SettlementValidationException("INVALID_IDEMPOTENCY_KEY", "Укажите один Idempotency-Key длиной от 1 до 128 печатных ASCII-символов без пробелов и запятых.");

        if (command.FromMemberId <= 0 || command.ToMemberId <= 0 ||
            command.FromMemberId == command.ToMemberId || command.Amount <= 0 ||
            command.Amount > ExpenseSplitCalculator.MaxAmount || decimal.Round(command.Amount, 2) != command.Amount)
            throw new SettlementValidationException("INVALID_SETTLEMENT_DATA", "Проверьте участников и сумму погашения.");

        // The repository owns the lock, permissions, replay check, and current debt validation.
        return await _settlements.SettleAsync(userId, tripId, command, idempotencyKey, ct);
    }
}
