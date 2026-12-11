using TripService.Domain;
using TripService.Domain.Debts;

namespace TripService.Application.Expenses;

public static class TripBalanceCalculator
{
    public static IReadOnlyList<ParticipantBalance> CalculateBalances(
        BalanceSource source)
    {
        var balances = source.Members.ToDictionary(
            member => member.MemberId,
            member => 0m);

        foreach (var expense in source.Expenses)
        {
            if (expense.TotalAmount <= 0 ||
                expense.Splits.Count == 0 ||
                expense.Splits.Any(s => s.ShareAmount < 0) ||
                expense.Splits.Sum(s => s.ShareAmount)
                    != expense.TotalAmount)
            {
                throw new InvalidOperationException(
                    "Обнаружен некорректный расход.");
            }

            ApplyChange(
                balances,
                expense.PaidByMemberId,
                expense.TotalAmount);

            foreach (var split in expense.Splits)
            {
                ApplyChange(
                    balances,
                    split.MemberId,
                    BalanceCalculator.CalculateBalance(
                        0m,
                        split.ShareAmount));
            }
        }

        foreach (var settlement in source.Settlements)
        {
            if (settlement.Amount <= 0 ||
                settlement.FromMemberId == settlement.ToMemberId)
            {
                throw new InvalidOperationException(
                    "Обнаружено некорректное погашение.");
            }

            ApplyChange(
                balances,
                settlement.FromMemberId,
                settlement.Amount);

            ApplyChange(
                balances,
                settlement.ToMemberId,
                -settlement.Amount);
        }

        if (balances.Values.Sum() != 0m)
        {
            throw new InvalidOperationException(
                "Сумма балансов участников не равна нулю.");
        }

        return balances
            .OrderBy(x => x.Key)
            .Select(x => new ParticipantBalance(
                x.Key,
                x.Value))
            .ToArray();
    }

    public static IReadOnlyList<OptimizedTransfer> Calculate(
        BalanceSource source)
    {
        var balances = CalculateBalances(source);

        var transfers =
            DebtCalculator.CalculateTransfers(balances);

        var members = source.Members.ToDictionary(
            member => member.MemberId);

        return transfers
            .Select(transfer => new OptimizedTransfer(
                transfer.DebtorParticipantId,
                members[transfer.DebtorParticipantId].Name,
                transfer.CreditorParticipantId,
                members[transfer.CreditorParticipantId].Name,
                transfer.Amount,
                members[transfer.CreditorParticipantId]
                    .TbankPaymentUrl))
            .ToArray();
    }

    private static void ApplyChange(
        Dictionary<int, decimal> balances,
        int memberId,
        decimal amount)
    {
        if (!balances.TryGetValue(
                memberId,
                out var currentBalance))
        {
            throw new InvalidOperationException(
                $"Участник {memberId} отсутствует в финансовых данных поездки.");
        }

        balances[memberId] = currentBalance + amount;
    }
}