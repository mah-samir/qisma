namespace Qisma.Api.Domain;

public enum SplitType
{
    /// <summary>Everyone in the split pays the same.</summary>
    Equal,

    /// <summary>Each person's amount is given, in the expense's own currency.</summary>
    Exact,

    /// <summary>Each person pays a percentage; the percentages add up to 100.</summary>
    Percentage,

    /// <summary>Each person pays in proportion to a number of shares, for example 2:1:1.</summary>
    Shares,
}

/// <summary>One person in a split and their value: ignored for Equal, an amount for Exact,
/// a percentage for Percentage, a share count for Shares.</summary>
public sealed record SplitPart(Guid MemberId, decimal Value);

public sealed record ShareAmount(Guid MemberId, long Minor);

/// <summary>A rule of the domain was broken by otherwise well-formed input (shown to users as a 422).</summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public static class SplitAllocator
{
    /// <summary>
    /// Shares <paramref name="total"/> minor units out in proportion to <paramref name="weights"/> with the
    /// largest remainder method: everyone gets the whole units of their exact share, then the few units left
    /// over go one each to the largest fractional remainders, ties going to whoever comes first.
    /// The parts always add up to the total, and no part is more than one unit away from its exact share.
    /// </summary>
    public static long[] Allocate(long total, IReadOnlyList<long> weights)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        if (weights.Count == 0)
        {
            throw new ArgumentException("At least one weight is needed.", nameof(weights));
        }

        if (weights.Any(w => w < 0))
        {
            throw new ArgumentException("Weights cannot be negative.", nameof(weights));
        }

        Int128 weightSum = 0;
        foreach (var weight in weights)
        {
            weightSum += weight;
        }

        if (weightSum == 0)
        {
            throw new ArgumentException("At least one weight must be above zero.", nameof(weights));
        }

        var parts = new long[weights.Count];
        var remainders = new Int128[weights.Count];
        long allocated = 0;
        for (var i = 0; i < weights.Count; i++)
        {
            var exact = (Int128)total * weights[i];
            parts[i] = (long)(exact / weightSum);
            remainders[i] = exact % weightSum;
            allocated += parts[i];
        }

        var leftover = total - allocated;
        var order = Enumerable.Range(0, weights.Count)
            .OrderByDescending(i => remainders[i])
            .ThenBy(i => i)
            .Take((int)leftover);
        foreach (var i in order)
        {
            parts[i]++;
        }

        return parts;
    }

    /// <summary>
    /// Splits an expense. <paramref name="original"/> is the amount as entered (the currency the values of an
    /// Exact split are in); <paramref name="converted"/> is the same amount in the group's currency, which is
    /// what gets shared out, so the parts always add up to the converted total.
    /// </summary>
    public static IReadOnlyList<ShareAmount> Split(SplitType type, Money original, Money converted, IReadOnlyList<SplitPart> parts)
    {
        if (parts.Count == 0)
        {
            throw new DomainException("split.empty", "Choose at least one person to split with.");
        }

        if (parts.Select(p => p.MemberId).Distinct().Count() != parts.Count)
        {
            throw new DomainException("split.duplicate", "Each person can appear only once in a split.");
        }

        if (original.Minor <= 0)
        {
            throw new DomainException("expense.amount", "The amount must be above zero.");
        }

        var weights = type switch
        {
            SplitType.Equal => parts.Select(_ => 1L).ToArray(),
            SplitType.Exact => ExactWeights(original, parts),
            SplitType.Percentage => PercentageWeights(parts),
            SplitType.Shares => ShareWeights(parts),
            _ => throw new ArgumentOutOfRangeException(nameof(type)),
        };

        var amounts = Allocate(converted.Minor, weights);
        return parts.Select((p, i) => new ShareAmount(p.MemberId, amounts[i])).ToList();
    }

    private static long[] ExactWeights(Money original, IReadOnlyList<SplitPart> parts)
    {
        var minors = new long[parts.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i].Value < 0)
            {
                throw new DomainException("split.negative", "Amounts in a split cannot be negative.");
            }

            try
            {
                minors[i] = Money.FromMajor(parts[i].Value, original.Currency).Minor;
            }
            catch (ArgumentException ex)
            {
                throw new DomainException("split.decimals", ex.Message);
            }
        }

        var sum = minors.Sum();
        if (sum != original.Minor)
        {
            var difference = new Money(original.Minor - sum, original.Currency);
            throw new DomainException(
                "split.exact_total",
                $"The amounts add up to {new Money(sum, original.Currency)}, not {original}. Difference: {difference}.");
        }

        return minors;
    }

    private static long[] PercentageWeights(IReadOnlyList<SplitPart> parts)
    {
        // Hundredths of a percent, so 33.33% is allowed and the check against 100% stays exact.
        var weights = ScaledPositive(parts, 100, "split.percentage", "Percentages must be above zero with at most two decimal places.");
        if (weights.Sum() != 100 * 100)
        {
            throw new DomainException("split.percentage_total", $"The percentages add up to {weights.Sum() / 100m}%, not 100%.");
        }

        return weights;
    }

    private static long[] ShareWeights(IReadOnlyList<SplitPart> parts) =>
        // Hundredths of a share, so half shares (1.5 : 1) work too.
        ScaledPositive(parts, 100, "split.shares", "Shares must be above zero with at most two decimal places.");

    private static long[] ScaledPositive(IReadOnlyList<SplitPart> parts, int scale, string code, string message)
    {
        var weights = new long[parts.Count];
        for (var i = 0; i < parts.Count; i++)
        {
            var scaled = parts[i].Value * scale;
            if (parts[i].Value <= 0 || scaled != decimal.Truncate(scaled) || scaled > int.MaxValue)
            {
                throw new DomainException(code, message);
            }

            weights[i] = (long)scaled;
        }

        return weights;
    }
}
