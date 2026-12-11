namespace TripService.Application.Expenses;

public static class ExpenseSplitCalculator
{
    public const decimal MaxAmount = 9999999999999999.99m;

    public static void ValidateTotalAmount(decimal totalAmount)
    {
        if (totalAmount <= 0 || totalAmount > MaxAmount || decimal.Round(totalAmount, 2) != totalAmount)
            throw new ExpenseValidationException("INVALID_EXPENSE_DATA", "Некорректная сумма расхода.");
    }

    public static IReadOnlyList<ExpenseShare> SplitEqually(decimal totalAmount, IReadOnlyList<int> memberIds)
    {
        ValidateTotalAmount(totalAmount);
        if (memberIds.Count == 0 || memberIds.Any(id => id <= 0) ||
            memberIds.Distinct().Count() != memberIds.Count)
            throw new ExpenseValidationException("INVALID_EXPENSE_SPLITS", "Укажите уникальных участников расхода.");

        var ids = memberIds.OrderBy(id => id).ToArray();
        long cents = (long)(totalAmount * 100m);
        long baseShare = cents / ids.Length;
        long remainder = cents % ids.Length;
        return ids.Select((id, i) => new ExpenseShare(id, (baseShare + (i < remainder ? 1 : 0)) / 100m)).ToArray();
    }

    public static IReadOnlyList<ExpenseShare> ValidateCustom(decimal totalAmount, IReadOnlyList<ExpenseShare> splits)
    {
        ValidateTotalAmount(totalAmount);
        if (splits.Count == 0)
            throw new ExpenseValidationException("INVALID_EXPENSE_SPLITS", "Укажите хотя бы одну долю.");

        var ids = new HashSet<int>();
        decimal sum = 0;
        foreach (var split in splits)
        {
            if (split is null || split.MemberId <= 0 || split.ShareAmount < 0 ||
                split.ShareAmount > totalAmount || decimal.Round(split.ShareAmount, 2) != split.ShareAmount ||
                !ids.Add(split.MemberId))
                throw new ExpenseValidationException("INVALID_EXPENSE_SPLITS", "Некорректная доля или повтор участника.");
            sum += split.ShareAmount;
            if (sum > totalAmount)
                throw new ExpenseValidationException("INVALID_EXPENSE_SPLITS", "Сумма долей превышает сумму расхода.");
        }
        if (sum != totalAmount)
            throw new ExpenseValidationException("INVALID_EXPENSE_SPLITS", "Сумма долей не совпадает с суммой расхода.");
        return splits.OrderBy(s => s.MemberId).ToArray();
    }
}
