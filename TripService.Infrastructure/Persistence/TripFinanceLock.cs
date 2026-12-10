using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace TripService.Infrastructure.Persistence;

public static class TripFinanceLock
{
    private const int LockNamespace = 0x5452464E;

    public static async Task AcquireAsync(
        AppDbContext context,
        int tripId,
        CancellationToken ct)
    {
        var transaction = context.Database.CurrentTransaction;

        if (transaction == null)
        {
            throw new InvalidOperationException(
                "Для блокировки необходима активная транзакция.");
        }

        if (transaction.GetDbTransaction().IsolationLevel
            != IsolationLevel.ReadCommitted)
        {
            throw new InvalidOperationException(
                "Необходим уровень изоляции ReadCommitted.");
        }

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({LockNamespace}, {tripId})",
            ct);
    }
}