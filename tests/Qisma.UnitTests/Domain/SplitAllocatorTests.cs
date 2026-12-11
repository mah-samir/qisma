using FsCheck;
using FsCheck.Xunit;
using Qisma.Api.Domain;

namespace Qisma.UnitTests.Domain;

public class SplitAllocatorTests
{
    private static readonly Currency Egp = Currency.Of("EGP");
    private static readonly Currency Usd = Currency.Of("USD");
    private static readonly Guid A = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = Guid.Parse("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = Guid.Parse("00000000-0000-0000-0000-00000000000c");

    [Fact]
    public void Leftover_piastres_go_to_the_first_people_when_remainders_tie() =>
        // 100.00 / 3 = 33.33 each, 1 piastre left: the first person gets it.
        SplitAllocator.Allocate(10000, [1, 1, 1]).ShouldBe([3334, 3333, 3333]);

    [Fact]
    public void Leftover_goes_to_the_largest_remainder_first() =>
        // 10 in 2:1:1 shares is 5, 2.5, 2.5: the one leftover goes to B (tie broken by order).
        SplitAllocator.Allocate(10, [2, 1, 1]).ShouldBe([5, 3, 2]);

    [Fact]
    public void A_zero_weight_gets_nothing() =>
        SplitAllocator.Allocate(999, [0, 1, 2]).ShouldBe([0, 333, 666]);

    [Fact]
    public void Equal_split()
    {
        var total = new Money(100_00, Egp);
        var shares = SplitAllocator.Split(SplitType.Equal, total, total, [new(A, 0), new(B, 0), new(C, 0)]);
        shares.Select(s => s.Minor).ShouldBe([3334, 3333, 3333]);
    }

    [Fact]
    public void Exact_split_must_add_up_to_the_total()
    {
        var total = new Money(100_00, Egp);
        var ex = Should.Throw<DomainException>(() =>
            SplitAllocator.Split(SplitType.Exact, total, total, [new(A, 60), new(B, 30)]));
        ex.Code.ShouldBe("split.exact_total");
        ex.Message.ShouldContain("10.00 EGP");
    }

    [Fact]
    public void Exact_split_in_a_foreign_currency_is_converted_proportionally()
    {
        // 30 USD at 48.50 = 1455.00 EGP; A had 20 USD, B 10 USD.
        var original = new Money(30_00, Usd);
        var converted = original.ConvertTo(Egp, 48.50m);
        var shares = SplitAllocator.Split(SplitType.Exact, original, converted, [new(A, 20), new(B, 10)]);
        shares.Select(s => s.Minor).ShouldBe([970_00, 485_00]);
    }

    [Fact]
    public void Percentages_must_add_up_to_100()
    {
        var total = new Money(100_00, Egp);
        Should.Throw<DomainException>(() =>
                SplitAllocator.Split(SplitType.Percentage, total, total, [new(A, 50), new(B, 40)]))
            .Code.ShouldBe("split.percentage_total");
    }

    [Fact]
    public void Percentages_with_two_decimals_work()
    {
        var total = new Money(100_00, Egp);
        var shares = SplitAllocator.Split(SplitType.Percentage, total, total, [new(A, 33.34m), new(B, 33.33m), new(C, 33.33m)]);
        shares.Select(s => s.Minor).ShouldBe([3334, 3333, 3333]);
    }

    [Fact]
    public void Shares_two_one_one()
    {
        var total = new Money(600_00, Egp);
        var shares = SplitAllocator.Split(SplitType.Shares, total, total, [new(A, 2), new(B, 1), new(C, 1)]);
        shares.Select(s => s.Minor).ShouldBe([300_00, 150_00, 150_00]);
    }

    [Fact]
    public void The_same_person_twice_is_refused()
    {
        var total = new Money(100, Egp);
        Should.Throw<DomainException>(() => SplitAllocator.Split(SplitType.Equal, total, total, [new(A, 0), new(A, 0)]))
            .Code.ShouldBe("split.duplicate");
    }

    // ---- Properties: these hold for every input FsCheck can find, not just the examples above. ----

    [Property(MaxTest = 500)]
    public bool Parts_always_add_up_to_the_total(NonNegativeInt total, NonEmptyArray<NonNegativeInt> rawWeights)
    {
        var weights = rawWeights.Get.Select(w => (long)w.Get).ToArray();
        if (weights.All(w => w == 0))
        {
            weights[0] = 1;
        }

        return SplitAllocator.Allocate(total.Get, weights).Sum() == total.Get;
    }

    [Property(MaxTest = 500)]
    public bool No_part_is_a_unit_or_more_away_from_its_exact_share(NonNegativeInt total, NonEmptyArray<PositiveInt> rawWeights)
    {
        var weights = rawWeights.Get.Select(w => (long)w.Get).ToArray();
        var parts = SplitAllocator.Allocate(total.Get, weights);
        var sum = (decimal)weights.Sum();
        return parts.Select((p, i) => Math.Abs(p - total.Get * weights[i] / sum)).All(diff => diff < 1);
    }

    [Property(MaxTest = 500)]
    public bool Equal_split_parts_differ_by_at_most_one_unit(PositiveInt total, PositiveInt people)
    {
        var count = people.Get % 20 + 1;
        var parts = SplitAllocator.Allocate(total.Get, Enumerable.Repeat(1L, count).ToArray());
        return parts.Max() - parts.Min() <= 1;
    }

    [Property(MaxTest = 300)]
    public bool Every_split_type_adds_up_to_the_converted_total(PositiveInt amount, PositiveInt rateTenThousandths, PositiveInt people, int seed)
    {
        var count = people.Get % 8 + 1;
        var random = new Random(seed);
        var members = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();
        var original = new Money(amount.Get, Usd);
        var converted = original.ConvertTo(Egp, rateTenThousandths.Get / 10_000m);
        if (converted.Minor == 0)
        {
            return true;
        }

        var equal = members.Select(m => new SplitPart(m, 0)).ToList();
        var shares = members.Select(_ => new SplitPart(Guid.Empty, random.Next(1, 5))).Select((p, i) => p with { MemberId = members[i] }).ToList();
        var exactMinor = SplitAllocator.Allocate(amount.Get, members.Select(_ => (long)random.Next(0, 10)).Append(1).Take(count).ToArray());
        var exact = members.Select((m, i) => new SplitPart(m, new Money(exactMinor[i], Usd).ToMajor())).ToList();
        var percentBasis = SplitAllocator.Allocate(100_00, members.Select(_ => (long)random.Next(1, 10)).ToArray());
        var percentages = members.Select((m, i) => new SplitPart(m, percentBasis[i] / 100m)).Where(p => p.Value > 0).ToList();

        return new[]
            {
                SplitAllocator.Split(SplitType.Equal, original, converted, equal),
                SplitAllocator.Split(SplitType.Shares, original, converted, shares),
                SplitAllocator.Split(SplitType.Exact, original, converted, exact),
                SplitAllocator.Split(SplitType.Percentage, original, converted, percentages),
            }
            .All(split => split.Sum(s => s.Minor) == converted.Minor && split.All(s => s.Minor >= 0));
    }
}
