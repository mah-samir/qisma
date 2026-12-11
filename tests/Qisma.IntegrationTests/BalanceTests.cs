using System.Net;
using System.Net.Http.Json;
using Qisma.Api.Features.Balances;
using Qisma.IntegrationTests.Infrastructure;

namespace Qisma.IntegrationTests;

public class BalanceTests(QismaApiFactory factory) : ApiTest(factory)
{
    [Fact]
    public async Task A_trip_settles_with_the_suggested_payments_and_ends_at_zero()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Dahab", "EGP", "Omar", "Laila");
        var (me, omar, laila) = (group.MyMemberId, group.Members[1].Id, group.Members[2].Id);
        await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Hotel", 900, me, [me, omar, laila]));
        await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Dinner", 300, omar, [me, omar, laila]));

        var balances = await sara.GetAsync<BalancesResponse>($"/api/groups/{group.Id}/balances");

        balances.Members.Single(m => m.MemberId == me).NetMinor.ShouldBe(50_000);
        balances.Members.Single(m => m.MemberId == omar).NetMinor.ShouldBe(-10_000);
        balances.Members.Single(m => m.MemberId == laila).NetMinor.ShouldBe(-40_000);
        balances.Members.Sum(m => m.NetMinor).ShouldBe(0);
        balances.SettleUp.Count.ShouldBe(2);
        balances.SettleUp.ShouldAllBe(t => t.ToMemberId == me);

        foreach (var transfer in balances.SettleUp)
        {
            var paid = await sara.Http.PostAsJsonAsync($"/api/groups/{group.Id}/settlements",
                new RecordSettlementRequest(transfer.FromMemberId, transfer.ToMemberId, transfer.AmountMinor / 100m, new DateOnly(2026, 12, 2), null));
            paid.ShouldHaveStatus(HttpStatusCode.Created);
        }

        var after = await sara.GetAsync<BalancesResponse>($"/api/groups/{group.Id}/balances");
        after.AllSettled.ShouldBeTrue();
        after.SettleUp.ShouldBeEmpty();
    }

    [Fact]
    public async Task Activity_lists_what_happened_newest_first()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Flat", "EGP", "Karim");
        var expense = await sara.AddExpenseOkAsync(group.Id,
            ApiClient.Expense("Rent", 15000, group.MyMemberId, group.Members.Select(m => m.Id)));
        await sara.Http.DeleteAsync($"/api/groups/{group.Id}/expenses/{expense.Id}");

        var activity = await sara.GetAsync<List<ActivityDto>>($"/api/groups/{group.Id}/activity");

        activity.Select(a => a.Kind).Take(2).ShouldBe(["expense.deleted", "expense.added"]);
        activity.ShouldAllBe(a => a.ActorName == "Sara");
    }

    [Fact]
    public async Task The_dashboard_totals_spending_by_category_month_and_member()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Flat", "EGP", "Karim");
        var everyone = group.Members.Select(m => m.Id).ToArray();
        await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Groceries", 400, group.MyMemberId, everyone, category: "groceries"));
        await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Pizza", 200, group.Members[1].Id, everyone, category: "food"));
        await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Snacks", 100, group.MyMemberId, everyone, category: "food"));

        var dashboard = await sara.GetAsync<DashboardResponse>($"/api/groups/{group.Id}/dashboard");

        dashboard.TotalMinor.ShouldBe(70_000);
        dashboard.ExpenseCount.ShouldBe(3);
        dashboard.ByCategory.Single(c => c.Category == "food").AmountMinor.ShouldBe(30_000);
        dashboard.ByMonth.Single().Month.ShouldBe("2026-12");
        dashboard.ByMember.Single(m => m.MemberId == group.MyMemberId).PaidMinor.ShouldBe(50_000);
        dashboard.ByMember.Sum(m => m.ShareMinor).ShouldBe(70_000);
    }
}
