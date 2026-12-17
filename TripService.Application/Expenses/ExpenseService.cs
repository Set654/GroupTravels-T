using TripService.Application.Trips;
using TripService.Application.Receipts;

namespace TripService.Application.Expenses;

public sealed class ExpenseService
{
    private readonly IExpenseRepository _expenses;
    private readonly ITripRepository _trips;

    private readonly IReceiptThumbnailGenerator _thumbnails;

    public ExpenseService(IExpenseRepository expenses, ITripRepository trips, IReceiptThumbnailGenerator thumbnails)
    {
        _expenses = expenses;
        _trips = trips;
        _thumbnails = thumbnails;
    }

    public Task<byte[]?> GetReceiptThumbnailAsync(int userId, int tripId, int expenseId, CancellationToken ct) =>
        _expenses.GetReceiptThumbnailAsync(userId, tripId, expenseId, ct);

    public async Task<IReadOnlyList<ExpenseItem>?> ListAsync(int userId, int tripId, CancellationToken ct)
    {
        if (await _trips.GetAccessAsync(userId, tripId, ct) is null) return null;
        return await _expenses.ListAsync(tripId, ct);
    }

    public async Task<int?> CreateAsync(int userId, int tripId, CreateExpenseCommand command, CancellationToken ct,
        Stream? receiptImage = null)
    {
        if (await _trips.GetAccessAsync(userId, tripId, ct) is null) return null;
        var title = command.Title?.Trim();
        var category = command.Category?.Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 500 ||
            string.IsNullOrWhiteSpace(category) || category.Length > 100)
            throw new ExpenseValidationException("INVALID_EXPENSE_DATA", "Проверьте название и категорию расхода.");

        ExpenseSplitCalculator.ValidateTotalAmount(command.TotalAmount);
        var splits = PrepareSplits(command);
        var members = await _trips.GetMembersAsync(tripId, ct);
        var accepted = members.Where(m => m.Status == "Accepted").Select(m => m.MemberId).ToHashSet();
        if (!accepted.Contains(command.PaidByMemberId) || splits.Any(s => !accepted.Contains(s.MemberId)))
            throw new ExpenseValidationException("MEMBER_NOT_IN_TRIP", "Плательщик и участники расхода должны быть принятыми участниками поездки.");

        // Generate the thumbnail before any database write. A failure cannot create a partial expense.
        var thumbnail = receiptImage is null ? null : await _thumbnails.GenerateAsync(receiptImage, ct);
        if (receiptImage is not null && (thumbnail is null ||
            thumbnail.Length is 0 or > ReceiptThumbnailLimits.MaxThumbnailBytes))
            throw ReceiptThumbnailException.GenerationFailed();

        return await _expenses.CreateAsync(userId, tripId, command.PaidByMemberId,
            title, category, command.TotalAmount, splits, ct, thumbnail);
    }

    private static IReadOnlyList<ExpenseShare> PrepareSplits(CreateExpenseCommand command)
    {
        var mode = command.SplitMode?.Trim();
        if (mode == "Equal" && command.MemberIds is not null && command.Splits is not { Count: > 0 })
            return ExpenseSplitCalculator.SplitEqually(command.TotalAmount, command.MemberIds);
        if ((mode is null or "Custom") && command.Splits is not null && command.MemberIds is not { Count: > 0 })
            return ExpenseSplitCalculator.ValidateCustom(command.TotalAmount, command.Splits);
        throw new ExpenseValidationException("INVALID_EXPENSE_SPLITS", "Укажите Equal с memberIds или Custom с splits.");
    }
}
