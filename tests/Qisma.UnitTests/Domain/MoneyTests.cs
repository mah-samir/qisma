using Qisma.Api.Domain;

namespace Qisma.UnitTests.Domain;

public class MoneyTests
{
    private static readonly Currency Egp = Currency.Of("EGP");
    private static readonly Currency Usd = Currency.Of("USD");

    [Theory]
    [InlineData("EGP", 2)]
    [InlineData("JPY", 0)]
    [InlineData("KWD", 3)]
    public void Currency_knows_its_minor_digits(string code, int digits) =>
        Currency.Of(code).MinorDigits.ShouldBe(digits);

    [Fact]
    public void Unknown_currency_is_refused() =>
        Should.Throw<ArgumentException>(() => Currency.Of("XYZ"));

    [Theory]
    [InlineData("12.50", "EGP", 1250)]
    [InlineData("1500", "JPY", 1500)]
    [InlineData("1.234", "KWD", 1234)]
    public void FromMajor_stores_minor_units(string amount, string code, long expected) =>
        Money.FromMajor(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture), Currency.Of(code)).Minor
            .ShouldBe(expected);

    [Fact]
    public void FromMajor_refuses_more_decimals_than_the_currency_has() =>
        Should.Throw<ArgumentException>(() => Money.FromMajor(10.005m, Egp));

    [Fact]
    public void ConvertTo_rounds_half_away_from_zero_to_the_target_minor_unit()
    {
        // 10.00 USD at 48.12345 = 481.2345 EGP -> 481.23
        new Money(1000, Usd).ConvertTo(Egp, 48.12345m).ShouldBe(new Money(48123, Egp));
        // 0.01 USD at 0.5 = 0.005 -> 0.01 (half away from zero)
        new Money(1, Usd).ConvertTo(Egp, 0.5m).ShouldBe(new Money(1, Egp));
    }

    [Fact]
    public void ConvertTo_the_same_currency_changes_nothing() =>
        new Money(1234, Egp).ConvertTo(Egp, 2m).ShouldBe(new Money(1234, Egp));

    [Fact]
    public void Adding_different_currencies_throws() =>
        Should.Throw<InvalidOperationException>(() => new Money(1, Egp) + new Money(1, Usd));

    [Fact]
    public void ToString_shows_the_currency_decimals() =>
        new Money(123456, Egp).ToString().ShouldBe("1234.56 EGP");
}
