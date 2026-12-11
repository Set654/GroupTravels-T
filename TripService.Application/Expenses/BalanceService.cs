using TripService.Application.Trips;

namespace TripService.Application.Expenses;

public sealed class BalanceService
{
    private readonly IExpenseRepository _expenses;
    private readonly ITripRepository _trips;

    public BalanceService(IExpenseRepository expenses, ITripRepository trips)
    {
        _expenses = expenses;
        _trips = trips;
    }

    public async Task<BalancesResponse?> GetAsync(int userId, int tripId, CancellationToken ct)
    {
        if (await _trips.GetAccessAsync(userId, tripId, ct) is null) return null;
        var source = await _expenses.GetBalanceSourceAsync(tripId, ct);
        return new BalancesResponse(tripId, TripBalanceCalculator.Calculate(source));
    }

    public async Task<OverallBalanceResponse> GetOverallAsync(int userId, CancellationToken ct)
    {
        var trips = await _trips.ListAsync(userId, DateOnly.FromDateTime(DateTime.UtcNow), ct);
        decimal owedToMe = 0m, iOwe = 0m;
        foreach (var trip in trips)
        {
            var access = await _trips.GetAccessAsync(userId, trip.TripId, ct);
            if (access is null) continue;
            var source = await _expenses.GetBalanceSourceAsync(trip.TripId, ct);
            var balance = TripBalanceCalculator.CalculateBalances(source)
                .Single(x => x.ParticipantId == access.MemberId).Balance;
            if (balance > 0) owedToMe += balance;
            else iOwe -= balance;
        }
        return new OverallBalanceResponse(owedToMe, iOwe);
    }
}

public sealed record OverallBalanceResponse(decimal OwedToMe, decimal IOwe);
