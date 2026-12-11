using System.Net;
using System.Net.Http.Json;
using Qisma.Api.Domain;
using Qisma.Api.Features.Expenses;
using Qisma.IntegrationTests.Infrastructure;

namespace Qisma.IntegrationTests;

public class ExpenseTests(QismaApiFactory factory) : ApiTest(factory)
{
    [Fact]
    public async Task An_equal_split_gives_the_leftover_piastre_to_the_first_members()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar", "Laila");
        var everyone = group.Members.Select(m => m.Id).ToArray();

        var expense = await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Taxi", 100, group.MyMemberId, everyone));

        expense.AmountMinor.ShouldBe(10_000);
        expense.Shares.Select(s => s.AmountMinor).ShouldBe([3334, 3333, 3333]);
    }

    [Fact]
    public async Task Exact_amounts_that_do_not_add_up_are_rejected_with_a_clear_code()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        var everyone = group.Members.Select(m => m.Id).ToArray();

        var response = await sara.AddExpenseAsync(group.Id,
            ApiClient.Expense("Dinner", 300, group.MyMemberId, everyone, SplitType.Exact, values: [100, 150]));

        response.ShouldHaveStatus(HttpStatusCode.UnprocessableEntity);
        (await ApiClient.ProblemAsync(response)).GetProperty("code").GetString().ShouldBe("split.exact_total");
    }

    [Fact]
    public async Task Sending_the_same_expense_twice_with_one_idempotency_key_saves_it_once()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        var request = ApiClient.Expense("Hotel", 1200, group.MyMemberId, group.Members.Select(m => m.Id));
        var key = Guid.NewGuid().ToString();

        var first = await sara.AddExpenseAsync(group.Id, request, key);
        var retry = await sara.AddExpenseAsync(group.Id, request, key);

        first.ShouldHaveStatus(HttpStatusCode.Created);
        retry.ShouldHaveStatus(HttpStatusCode.Created);
        retry.Headers.Contains("Idempotent-Replayed").ShouldBeTrue();
        (await retry.Content.ReadFromJsonAsync<ExpenseDto>(ApiClient.Json))!.Id
            .ShouldBe((await first.Content.ReadFromJsonAsync<ExpenseDto>(ApiClient.Json))!.Id);
        (await sara.GetAsync<ExpensePage>($"/api/groups/{group.Id}/expenses")).Total.ShouldBe(1);
    }

    [Fact]
    public async Task Reusing_an_idempotency_key_for_a_different_expense_is_refused()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        var everyone = group.Members.Select(m => m.Id).ToArray();
        var key = Guid.NewGuid().ToString();

        await sara.AddExpenseAsync(group.Id, ApiClient.Expense("Hotel", 1200, group.MyMemberId, everyone), key);
        var other = await sara.AddExpenseAsync(group.Id, ApiClient.Expense("Bus", 80, group.MyMemberId, everyone), key);

        other.ShouldHaveStatus(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Editing_needs_the_current_version_and_a_stale_edit_gets_the_latest_copy()
    {
        using var sara = Factory.CreateApiClient();
        using var omar = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        await omar.RegisterAsync("Omar");
        var group = await sara.CreateGroupAsync("Flat", "EGP");
        var invite = await (await sara.Http.PostAsJsonAsync($"/api/groups/{group.Id}/invites", new { memberId = (Guid?)null }))
            .Content.ReadFromJsonAsync<Qisma.Api.Features.Groups.InviteDto>();
        await omar.Http.PostAsync($"/api/invites/{invite!.Token}/accept", null);
        group = await sara.GetAsync<Qisma.Api.Features.Groups.GroupDto>($"/api/groups/{group.Id}");
        var everyone = group.Members.Select(m => m.Id).ToArray();
        // Omar added it, so both he (its creator) and Sara (the owner) may edit it.
        var expense = await omar.AddExpenseOkAsync(group.Id, ApiClient.Expense("Internet", 650, group.MyMemberId, everyone));
        var url = $"/api/groups/{group.Id}/expenses/{expense.Id}";

        (await sara.PutAsync(url, ApiClient.Expense("Internet", 700, group.MyMemberId, everyone), etag: null))
            .ShouldHaveStatus(HttpStatusCode.PreconditionRequired);

        // Omar edits first; Sara is still holding the old version.
        (await omar.PutAsync(url, ApiClient.Expense("Internet (Dec)", 650, group.MyMemberId, everyone), expense.ETag))
            .ShouldHaveStatus(HttpStatusCode.OK);
        var stale = await sara.PutAsync(url, ApiClient.Expense("Internet", 700, group.MyMemberId, everyone), expense.ETag);

        stale.ShouldHaveStatus(HttpStatusCode.PreconditionFailed);
        var problem = await ApiClient.ProblemAsync(stale);
        problem.GetProperty("latest").GetProperty("description").GetString().ShouldBe("Internet (Dec)");
        var latestTag = problem.GetProperty("latest").GetProperty("eTag").GetString();
        (await sara.PutAsync(url, ApiClient.Expense("Internet", 700, group.MyMemberId, everyone), latestTag))
            .ShouldHaveStatus(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_deleted_expense_leaves_the_balances_and_can_be_restored()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        var expense = await sara.AddExpenseOkAsync(group.Id,
            ApiClient.Expense("Hotel", 1000, group.MyMemberId, group.Members.Select(m => m.Id)));
        var url = $"/api/groups/{group.Id}/expenses/{expense.Id}";

        (await sara.Http.DeleteAsync(url)).ShouldHaveStatus(HttpStatusCode.NoContent);
        (await sara.GetAsync<ExpensePage>($"/api/groups/{group.Id}/expenses")).Total.ShouldBe(0);
        (await sara.GetAsync<Qisma.Api.Features.Balances.BalancesResponse>($"/api/groups/{group.Id}/balances")).AllSettled.ShouldBeTrue();

        (await sara.Http.PostAsync($"{url}/restore", null)).EnsureSuccessStatusCode();
        (await sara.GetAsync<Qisma.Api.Features.Balances.BalancesResponse>($"/api/groups/{group.Id}/balances")).AllSettled.ShouldBeFalse();
    }

    [Fact]
    public async Task People_outside_the_group_cannot_see_its_expenses()
    {
        using var sara = Factory.CreateApiClient();
        using var stranger = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        await stranger.RegisterAsync("Stranger");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");

        (await stranger.Http.GetAsync($"/api/groups/{group.Id}/expenses")).ShouldHaveStatus(HttpStatusCode.NotFound);
        (await stranger.AddExpenseAsync(group.Id, ApiClient.Expense("Sneaky", 10, group.MyMemberId, [group.MyMemberId])))
            .ShouldHaveStatus(HttpStatusCode.NotFound);
    }
}
