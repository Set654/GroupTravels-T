namespace TripService.Application.Expenses;

public sealed class ExpenseValidationException : ArgumentException
{
    public string Code { get; }
    public ExpenseValidationException(string code, string message) : base(message) => Code = code;
}
