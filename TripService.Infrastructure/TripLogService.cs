using TripService.Application.Trips;

namespace TripService.Application.Logs;

public sealed class TripLogService
{
    private readonly ILogRepository _logRepository;
    private readonly ITripRepository _tripRepository;

    public TripLogService(
        ILogRepository logRepository,
        ITripRepository tripRepository)
    {
        _logRepository = logRepository;
        _tripRepository = tripRepository;
    }

    public async Task<IReadOnlyList<LogInfo>?> GetLogsAsync(
        int userId,
        int tripId,
        CancellationToken ct)
    {
        var access = await _tripRepository.GetAccessAsync(
            userId,
            tripId,
            ct);

        if (access is null)
        {
            return null;
        }

        return await _logRepository.ListAsync(
            tripId,
            ct);
    }
}