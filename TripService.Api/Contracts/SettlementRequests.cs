namespace TripService.Api.Contracts;

public sealed class SettleDebtRequest
{
    public int FromMemberId { get; set; }
    public int ToMemberId { get; set; }
    public decimal Amount { get; set; }
}
