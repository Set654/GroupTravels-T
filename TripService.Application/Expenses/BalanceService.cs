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
}
