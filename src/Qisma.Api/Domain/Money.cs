using System.Globalization;

namespace Qisma.Api.Domain;

/// <summary>
/// An ISO 4217 currency and how many digits its minor unit has (EGP 2, JPY 0, KWD 3).
/// </summary>
public sealed record Currency
{
    private static readonly Dictionary<string, Currency> Known = new[]
    {
        new Currency("EGP", 2), new Currency("SAR", 2), new Currency("AED", 2), new Currency("USD", 2),
        new Currency("EUR", 2), new Currency("GBP", 2), new Currency("QAR", 2), new Currency("TRY", 2),
        new Currency("MAD", 2), new Currency("JOD", 3), new Currency("KWD", 3), new Currency("BHD", 3),
        new Currency("OMR", 3), new Currency("JPY", 0),
    }.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);

    private Currency(string code, int minorDigits)
    {
        Code = code;
        MinorDigits = minorDigits;
    }

    public string Code { get; }

    public int MinorDigits { get; }

    /// <summary>10 ^ MinorDigits: how many minor units make one major unit.</summary>
    public long MinorPerMajor => MinorDigits switch { 0 => 1, 1 => 10, 2 => 100, 3 => 1000, _ => throw new InvalidOperationException() };

    public static IReadOnlyCollection<Currency> All => Known.Values;

    public static bool IsSupported(string? code) => code is not null && Known.ContainsKey(code);

    public static Currency Of(string code) =>
        Known.TryGetValue(code, out var currency)
            ? currency
            : throw new ArgumentException($"Currency '{code}' is not supported.", nameof(code));

    public override string ToString() => Code;
}

/// <summary>
/// An amount of money held as whole minor units (piastres, cents, fils), never as a floating point number.
/// </summary>
public readonly record struct Money(long Minor, Currency Currency)
{
    public static Money Zero(Currency currency) => new(0, currency);

    /// <summary>Builds money from a decimal amount such as 12.50, refusing more decimals than the currency has.</summary>
    public static Money FromMajor(decimal amount, Currency currency)
    {
        var scaled = amount * currency.MinorPerMajor;
        if (scaled != decimal.Truncate(scaled))
        {
            throw new ArgumentException(
                $"{currency.Code} amounts can have at most {currency.MinorDigits} decimal places.", nameof(amount));
        }

        return new Money(checked((long)scaled), currency);
    }

    public decimal ToMajor() => (decimal)Minor / Currency.MinorPerMajor;

    /// <summary>
    /// Converts to another currency at <paramref name="rate"/> (units of target per unit of this currency),
    /// rounding half away from zero to the target's minor unit.
    /// </summary>
    public Money ConvertTo(Currency target, decimal rate)
    {
        if (rate <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rate), "An exchange rate must be positive.");
        }

        if (target == Currency)
        {
            return this;
        }

        var targetMajor = ToMajor() * rate;
        var targetMinor = decimal.Round(targetMajor * target.MinorPerMajor, 0, MidpointRounding.AwayFromZero);
        return new Money(checked((long)targetMinor), target);
    }

    public static Money operator +(Money left, Money right) => new(checked(left.Minor + right.Minor), SameCurrency(left, right));

    public static Money operator -(Money left, Money right) => new(checked(left.Minor - right.Minor), SameCurrency(left, right));

    public static Money operator -(Money value) => new(-value.Minor, value.Currency);

    public override string ToString() =>
        ToMajor().ToString("F" + Currency.MinorDigits, CultureInfo.InvariantCulture) + " " + Currency.Code;

    private static Currency SameCurrency(Money left, Money right) =>
        left.Currency == right.Currency
            ? left.Currency
            : throw new InvalidOperationException($"Cannot combine {left.Currency} and {right.Currency}.");
}
