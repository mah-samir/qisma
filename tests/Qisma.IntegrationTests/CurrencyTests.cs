using System.Net;
using Qisma.IntegrationTests.Infrastructure;

namespace Qisma.IntegrationTests;

public class CurrencyTests(QismaApiFactory factory) : ApiTest(factory)
{
    [Fact]
    public async Task A_rate_typed_by_the_user_is_used_as_is()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");

        var expense = await sara.AddExpenseOkAsync(group.Id,
            ApiClient.Expense("Diving", 120, group.MyMemberId, group.Members.Select(m => m.Id), currency: "USD", rate: 48.5m));

        expense.OriginalMinor.ShouldBe(12_000);
        expense.OriginalCurrency.ShouldBe("USD");
        expense.AmountMinor.ShouldBe(582_000);
        expense.Shares.Sum(s => s.AmountMinor).ShouldBe(582_000);
        Factory.Rates.Calls.ShouldBe(0);
    }

    [Fact]
    public async Task Without_a_rate_the_days_rate_is_fetched_once_and_cached()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        var everyone = group.Members.Select(m => m.Id).ToArray();

        var first = await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Diving", 100, group.MyMemberId, everyone, currency: "USD"));
        await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Boat", 10, group.MyMemberId, everyone, currency: "USD"));

        first.Rate.ShouldBe(48.25m);
        first.AmountMinor.ShouldBe(482_500);
        Factory.Rates.Calls.ShouldBe(1);
    }

    [Fact]
    public async Task When_the_rates_service_is_down_the_last_stored_rate_is_used()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP");
        await sara.GetAsync<Qisma.Api.Features.Rates.RateQuote>("/api/rates?from=USD&to=EGP");
        await Factory.ResetCachedRatesAsync();
        Factory.Rates.Failing = true;

        var quote = await sara.GetAsync<Qisma.Api.Features.Rates.RateQuote>("/api/rates?from=USD&to=EGP");

        quote.Rate.ShouldBe(48.25m);
        quote.Source.ShouldBe("stored");
    }

    [Fact]
    public async Task With_no_rate_anywhere_the_user_is_asked_to_type_one()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        Factory.Rates.Failing = true;

        var response = await sara.AddExpenseAsync(group.Id,
            ApiClient.Expense("Diving", 100, group.MyMemberId, group.Members.Select(m => m.Id), currency: "USD"));

        response.ShouldHaveStatus(HttpStatusCode.UnprocessableEntity);
        (await ApiClient.ProblemAsync(response)).GetProperty("code").GetString().ShouldBe("rate.unavailable");
    }
}
