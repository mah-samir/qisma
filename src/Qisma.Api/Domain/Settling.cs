namespace Qisma.Api.Domain;

/// <summary>A suggested payment: <see cref="From"/> pays <see cref="To"/> this many minor units.</summary>
public sealed record Transfer(Guid From, Guid To, long Minor);

/// <summary>What one person paid and owes inside a group, all in the group's currency.</summary>
public sealed record MemberBalance(Guid MemberId, long Paid, long Share, long Net);

public sealed record ExpenseLedgerEntry(Guid PaidBy, long Amount, IReadOnlyList<ShareAmount> Shares);

public sealed record SettlementLedgerEntry(Guid From, Guid To, long Amount);

public static class BalanceCalculator
{
    /// <summary>
    /// Net balance per member: what they paid for the group, minus their shares of expenses, plus payments
    /// they made to others, minus payments they received. Positive means the group owes them.
    /// Balances always add up to zero.
    /// </summary>
    public static IReadOnlyList<MemberBalance> Calculate(
        IReadOnlyList<Guid> members,
        IEnumerable<ExpenseLedgerEntry> expenses,
        IEnumerable<SettlementLedgerEntry> settlements)
    {
        var paid = new Dictionary<Guid, long>();
        var share = new Dictionary<Guid, long>();
        foreach (var expense in expenses)
        {
            paid[expense.PaidBy] = checked(paid.GetValueOrDefault(expense.PaidBy) + expense.Amount);
            foreach (var part in expense.Shares)
            {
                share[part.MemberId] = checked(share.GetValueOrDefault(part.MemberId) + part.Minor);
            }
        }

        return FromTotals(members, paid, share, settlements);
    }

    /// <summary>The same rule from totals already added up per member (what the database query returns).</summary>
    public static IReadOnlyList<MemberBalance> FromTotals(
        IReadOnlyList<Guid> members,
        IReadOnlyDictionary<Guid, long> paidByMember,
        IReadOnlyDictionary<Guid, long> shareByMember,
        IEnumerable<SettlementLedgerEntry> settlements)
    {
        var settled = new Dictionary<Guid, long>();
        foreach (var payment in settlements)
        {
            settled[payment.From] = checked(settled.GetValueOrDefault(payment.From) + payment.Amount);
            settled[payment.To] = checked(settled.GetValueOrDefault(payment.To) - payment.Amount);
        }

        return members
            .Select(m =>
            {
                var paid = paidByMember.GetValueOrDefault(m);
                var share = shareByMember.GetValueOrDefault(m);
                return new MemberBalance(m, paid, share, paid - share + settled.GetValueOrDefault(m));
            })
            .ToList();
    }
}

public static class SettlementPlanner
{
    /// <summary>
    /// Suggests payments that bring every balance to zero. Greedy: the person who owes the most pays the
    /// person owed the most, as much as either side allows, and that repeats. Each payment clears at least
    /// one person, so n people with non-zero balances need at most n - 1 payments. Finding the true minimum
    /// is NP-hard (it hides a subset-sum problem); the greedy result is usually optimal for real groups.
    /// Ties are broken by the order of <paramref name="balances"/>, so the plan is stable between calls.
    /// </summary>
    public static IReadOnlyList<Transfer> Plan(IReadOnlyList<(Guid MemberId, long Net)> balances)
    {
        if (balances.Sum(b => b.Net) != 0)
        {
            throw new ArgumentException("Balances must add up to zero.", nameof(balances));
        }

        var creditors = balances
            .Select((b, index) => (b.MemberId, Amount: b.Net, index))
            .Where(b => b.Amount > 0)
            .ToList();
        var debtors = balances
            .Select((b, index) => (b.MemberId, Amount: -b.Net, index))
            .Where(b => b.Amount > 0)
            .ToList();

        var transfers = new List<Transfer>();
        while (creditors.Count > 0 && debtors.Count > 0)
        {
            var c = Largest(creditors);
            var d = Largest(debtors);
            var amount = Math.Min(creditors[c].Amount, debtors[d].Amount);
            transfers.Add(new Transfer(debtors[d].MemberId, creditors[c].MemberId, amount));

            creditors[c] = creditors[c] with { Amount = creditors[c].Amount - amount };
            debtors[d] = debtors[d] with { Amount = debtors[d].Amount - amount };
            if (creditors[c].Amount == 0)
            {
                creditors.RemoveAt(c);
            }

            if (debtors[d].Amount == 0)
            {
                debtors.RemoveAt(d);
            }
        }

        return transfers;
    }

    private static int Largest(List<(Guid MemberId, long Amount, int Index)> list)
    {
        var best = 0;
        for (var i = 1; i < list.Count; i++)
        {
            if (list[i].Amount > list[best].Amount
                || (list[i].Amount == list[best].Amount && list[i].Index < list[best].Index))
            {
                best = i;
            }
        }

        return best;
    }
}
