using Microsoft.EntityFrameworkCore;
using TripService.Application.Logs;
using TripService.Infrastructure.Persistence;

namespace TripService.Infrastructure.Repositories;

public sealed class LogRepository : ILogRepository
{
    private readonly AppDbContext _context;

    public LogRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<LogInfo>> ListAsync(
        int tripId,
        CancellationToken ct)
    {
        return await _context.Logs
            .AsNoTracking()
            .Where(l => l.TripId == tripId)
            .OrderByDescending(l => l.Timestamp)
            .ThenByDescending(l => l.Id)
            .Select(l => new LogInfo(
                l.Id,
                l.TripId,
                l.UserId,
                l.User == null ? null : l.User.Name,
                l.ActionType,
                l.ActionMessage,
                l.FromMemberId,
                l.ToMemberId,
                l.Amount,
                l.Timestamp))
            .ToListAsync(ct);
    }
}