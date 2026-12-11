using System.Net;
using System.Net.Http.Json;
using Qisma.Api.Domain;
using Qisma.Api.Features.Groups;
using Qisma.IntegrationTests.Infrastructure;

namespace Qisma.IntegrationTests;

public class GroupTests(QismaApiFactory factory) : ApiTest(factory)
{
    [Fact]
    public async Task Creating_a_group_makes_me_owner_and_adds_placeholders_in_order()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");

        var group = await sara.CreateGroupAsync("Dahab trip", "EGP", "Omar", "Laila");

        group.MyRole.ShouldBe(MemberRole.Owner);
        group.Members.Select(m => m.DisplayName).ShouldBe(["Sara", "Omar", "Laila"]);
        group.Members.Count(m => m.IsPlaceholder).ShouldBe(2);
        var list = await sara.GetAsync<List<GroupSummaryDto>>("/api/groups");
        list.ShouldHaveSingleItem().MemberCount.ShouldBe(3);
    }

    [Fact]
    public async Task People_outside_a_group_get_404_not_403()
    {
        using var sara = Factory.CreateApiClient();
        using var stranger = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        await stranger.RegisterAsync("Stranger");
        var group = await sara.CreateGroupAsync("Private");

        (await stranger.Http.GetAsync($"/api/groups/{group.Id}")).ShouldHaveStatus(HttpStatusCode.NotFound);
        (await stranger.Http.GetAsync($"/api/groups/{group.Id}/expenses")).ShouldHaveStatus(HttpStatusCode.NotFound);
        (await stranger.Http.GetAsync($"/api/groups/{group.Id}/balances")).ShouldHaveStatus(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Updating_a_group_needs_If_Match_and_rejects_a_stale_ETag()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Flat");
        var url = $"/api/groups/{group.Id}";
        var etag = (await sara.Http.GetAsync(url)).Headers.ETag!.ToString();

        (await sara.PutAsync(url, new UpdateGroupRequest("Flat 12", "EGP"), null)).ShouldHaveStatus(HttpStatusCode.PreconditionRequired);
        (await sara.PutAsync(url, new UpdateGroupRequest("Flat 12", "EGP"), etag)).ShouldHaveStatus(HttpStatusCode.OK);
        (await sara.PutAsync(url, new UpdateGroupRequest("Flat 12B", "EGP"), etag)).ShouldHaveStatus(HttpStatusCode.PreconditionFailed);
    }

    [Fact]
    public async Task Only_the_owner_changes_settings()
    {
        using var sara = Factory.CreateApiClient();
        using var omar = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        await omar.RegisterAsync("Omar");
        var group = await sara.CreateGroupAsync("Flat");
        var invite = await (await sara.Http.PostAsJsonAsync($"/api/groups/{group.Id}/invites", new CreateInviteRequest(null))).Content.ReadFromJsonAsync<InviteDto>();
        await ApiClient.EnsureSuccess(await omar.Http.PostAsync($"/api/invites/{invite!.Token}/accept", null));

        var etag = (await omar.Http.GetAsync($"/api/groups/{group.Id}")).Headers.ETag!.ToString();
        (await omar.PutAsync($"/api/groups/{group.Id}", new UpdateGroupRequest("Mine now", "EGP"), etag)).ShouldHaveStatus(HttpStatusCode.Forbidden);
        (await omar.Http.PostAsJsonAsync($"/api/groups/{group.Id}/members", new AddMemberRequest("Karim"))).ShouldHaveStatus(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Currency_is_locked_once_there_are_expenses()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Taxi", 100, group.MyMemberId, group.Members.Select(m => m.Id)));

        var etag = (await sara.Http.GetAsync($"/api/groups/{group.Id}")).Headers.ETag!.ToString();
        var response = await sara.PutAsync($"/api/groups/{group.Id}", new UpdateGroupRequest("Trip", "USD"), etag);

        response.ShouldHaveStatus(HttpStatusCode.Conflict);
        (await ApiClient.ProblemAsync(response)).GetProperty("code").GetString().ShouldBe("group.currency_locked");
    }

    [Fact]
    public async Task Archived_groups_are_read_only_until_unarchived()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Old trip", "EGP", "Omar");
        await ApiClient.EnsureSuccess(await sara.Http.PostAsync($"/api/groups/{group.Id}/archive", null));

        var expense = ApiClient.Expense("Late taxi", 50, group.MyMemberId, group.Members.Select(m => m.Id));
        (await sara.AddExpenseAsync(group.Id, expense)).ShouldHaveStatus(HttpStatusCode.Conflict);

        await ApiClient.EnsureSuccess(await sara.Http.PostAsync($"/api/groups/{group.Id}/unarchive", null));
        (await sara.AddExpenseAsync(group.Id, expense)).ShouldHaveStatus(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_member_with_a_balance_cant_be_removed_until_settled()
    {
        using var sara = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        var omar = group.Members[1].Id;
        await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Taxi", 100, group.MyMemberId, [group.MyMemberId, omar]));

        var refused = await sara.Http.DeleteAsync($"/api/groups/{group.Id}/members/{omar}");
        refused.ShouldHaveStatus(HttpStatusCode.Conflict);
        (await ApiClient.ProblemAsync(refused)).GetProperty("detail").GetString()!.ShouldContain("50.00 EGP");

        await ApiClient.EnsureSuccess(await sara.Http.PostAsJsonAsync($"/api/groups/{group.Id}/settlements",
            new { fromMemberId = omar, toMemberId = group.MyMemberId, amount = 50m, date = "2026-12-02" }));
        (await sara.Http.DeleteAsync($"/api/groups/{group.Id}/members/{omar}")).ShouldHaveStatus(HttpStatusCode.NoContent);
    }
}
