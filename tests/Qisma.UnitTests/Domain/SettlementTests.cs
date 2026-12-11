using FsCheck;
using FsCheck.Xunit;
using Qisma.Api.Domain;

namespace Qisma.UnitTests.Domain;

public class SettlementTests
{
    private static readonly Guid Sara = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Omar = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid Laila = Guid.Parse("00000000-0000-0000-0000-000000000003");

    [Fact]
    public void Balances_count_what_was_paid_shared_and_settled()
    {
        // Sara paid 600 for dinner split by three; Omar then paid Sara 100.
        var balances = BalanceCalculator.Calculate(
            [Sara, Omar, Laila],
            [new ExpenseLedgerEntry(Sara, 600_00, [new(Sara, 200_00), new(Omar, 200_00), new(Laila, 200_00)])],
            [new SettlementLedgerEntry(Omar, Sara, 100_00)]);

        balances.ShouldBe([
            new MemberBalance(Sara, 600_00, 200_00, 300_00),
            new MemberBalance(Omar, 0, 200_00, -100_00),
            new MemberBalance(Laila, 0, 200_00, -200_00),
        ]);
    }

    [Fact]
    public void Plan_pays_the_largest_creditor_from_the_largest_debtor()
    {
        var plan = SettlementPlanner.Plan([(Sara, 300_00), (Omar, -100_00), (Laila, -200_00)]);
        plan.ShouldBe([new Transfer(Laila, Sara, 200_00), new Transfer(Omar, Sara, 100_00)]);
    }

    [Fact]
    public void Settled_group_needs_no_payments() =>
        SettlementPlanner.Plan([(Sara, 0), (Omar, 0)]).ShouldBeEmpty();

    [Fact]
    public void Unbalanced_input_is_refused() =>
        Should.Throw<ArgumentException>(() => SettlementPlanner.Plan([(Sara, 1)]));

    [Property(MaxTest = 300)]
    public bool Balances_always_add_up_to_zero_and_the_plan_settles_everyone(PositiveInt people, NonEmptyArray<PositiveInt> amounts, int seed)
    {
        var random = new Random(seed);
        var members = Enumerable.Range(0, people.Get % 9 + 2).Select(_ => Guid.NewGuid()).ToList();

        var expenses = amounts.Get.Select(amount =>
        {
            var participants = members.Where(_ => random.Next(2) == 0).ToList();
            if (participants.Count == 0)
            {
                participants.Add(members[random.Next(members.Count)]);
            }

            var total = new Money(amount.Get, Currency.Of("EGP"));
            var parts = participants.Select(m => new SplitPart(m, random.Next(1, 4))).ToList();
            return new ExpenseLedgerEntry(
                members[random.Next(members.Count)], total.Minor, SplitAllocator.Split(SplitType.Shares, total, total, parts));
        }).ToList();

        var settlements = Enumerable.Range(0, random.Next(3))
            .Select(_ => new SettlementLedgerEntry(members[random.Next(members.Count)], members[random.Next(members.Count)], random.Next(1, 10_000)))
            .ToList();

        var balances = BalanceCalculator.Calculate(members, expenses, settlements);
        if (balances.Sum(b => b.Net) != 0)
        {
            return false;
        }

        var plan = SettlementPlanner.Plan(balances.Select(b => (b.MemberId, b.Net)).ToList());
        var after = balances.ToDictionary(b => b.MemberId, b => b.Net);
        foreach (var t in plan)
        {
            after[t.From] += t.Minor;
            after[t.To] -= t.Minor;
        }

        var nonZero = balances.Count(b => b.Net != 0);
        return after.Values.All(v => v == 0)
            && plan.All(t => t.Minor > 0 && t.From != t.To)
            && plan.Count <= Math.Max(0, nonZero - 1);
    }

    [Property(MaxTest = 300)]
    public bool Nobody_both_pays_and_receives(NonEmptyArray<int> raw)
    {
        var values = raw.Get.Select(v => (long)v).ToList();
        values.Add(-values.Sum());
        var balances = values.Select(v => (Guid.NewGuid(), v)).ToList();
        var plan = SettlementPlanner.Plan(balances);
        return !plan.Select(t => t.From).Intersect(plan.Select(t => t.To)).Any();
    }
}
