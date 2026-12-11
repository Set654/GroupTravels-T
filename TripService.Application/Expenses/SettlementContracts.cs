namespace TripService.Application.Expenses;

public sealed record SettleDebtCommand(
    int FromMemberId,
    int ToMemberId,
    decimal Amount);

public enum SettlementStatus
{
    Confirmed,
    Forbidden,
    NotFound,
    Conflict,
    AlreadyConfirmed
}

public sealed record SettlementResult(
    SettlementStatus Status);

public interface ISettlementRepository
{
    Task<SettlementResult> SettleAsync(
        int userId,
        int tripId,
        SettleDebtCommand command,
        string idempotencyKey,
        CancellationToken ct);
}