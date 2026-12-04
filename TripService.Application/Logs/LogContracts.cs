namespace TripService.Application.Logs;

public sealed record LogInfo(
    int LogId,
    int TripId,
    int? UserId,
    string? UserName,
    string ActionType,
    string ActionMessage,
    int? FromMemberId,
    int? ToMemberId,
    decimal? Amount,
    DateTime Timestamp);

public interface ILogRepository
{
    Task<IReadOnlyList<LogInfo>> ListAsync(
        int tripId,
        CancellationToken ct);
}