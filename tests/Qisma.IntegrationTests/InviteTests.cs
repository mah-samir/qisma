using System.Net;
using System.Net.Http.Json;
using Qisma.Api.Features.Groups;
using Qisma.IntegrationTests.Infrastructure;

namespace Qisma.IntegrationTests;

public class InviteTests(QismaApiFactory factory) : ApiTest(factory)
{
    [Fact]
    public async Task Joining_through_a_placeholder_invite_claims_that_seat_and_its_history()
    {
        using var sara = Factory.CreateApiClient();
        using var omar = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        var omarUser = await omar.RegisterAsync("Omar Real");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        var placeholder = group.Members[1];
        await sara.AddExpenseOkAsync(group.Id, ApiClient.Expense("Hotel", 1000, group.MyMemberId, [group.MyMemberId, placeholder.Id]));

        var invite = await (await sara.Http.PostAsJsonAsync($"/api/groups/{group.Id}/invites", new CreateInviteRequest(placeholder.Id)))
            .Content.ReadFromJsonAsync<InviteDto>();
        invite!.Url.ShouldContain("/join/");
        invite.ForMember.ShouldBe("Omar");

        // Anyone with the link can see what it's for before signing in.
        using var anonymous = Factory.CreateClient();
        var preview = await anonymous.GetFromJsonAsync<InvitePreviewDto>($"/api/invites/{invite.Token}");
        preview!.GroupName.ShouldBe("Trip");
        preview.PlaceholderName.ShouldBe("Omar");
        preview.InvitedBy.ShouldBe("Sara");

        var joined = await (await omar.Http.PostAsync($"/api/invites/{invite.Token}/accept", null)).Content.ReadFromJsonAsync<JoinResultDto>();
        joined!.GroupId.ShouldBe(group.Id);

        var omarsView = await omar.GetAsync<GroupDto>($"/api/groups/{group.Id}");
        omarsView.MyMemberId.ShouldBe(placeholder.Id);
        omarsView.Members.Count.ShouldBe(2);
        omarsView.Members.Single(m => m.IsMe).IsPlaceholder.ShouldBeFalse();
        omarUser.DisplayName.ShouldBe("Omar Real");
    }

    [Fact]
    public async Task A_placeholder_invite_works_once()
    {
        using var sara = Factory.CreateApiClient();
        using var omar = Factory.CreateApiClient();
        using var other = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        await omar.RegisterAsync("Omar");
        await other.RegisterAsync("Other");
        var group = await sara.CreateGroupAsync("Trip", "EGP", "Omar");
        var invite = await (await sara.Http.PostAsJsonAsync($"/api/groups/{group.Id}/invites", new CreateInviteRequest(group.Members[1].Id)))
            .Content.ReadFromJsonAsync<InviteDto>();

        await ApiClient.EnsureSuccess(await omar.Http.PostAsync($"/api/invites/{invite!.Token}/accept", null));
        (await other.Http.PostAsync($"/api/invites/{invite.Token}/accept", null)).ShouldHaveStatus(HttpStatusCode.Gone);
    }

    [Fact]
    public async Task An_open_invite_lets_several_people_join_until_it_expires()
    {
        using var sara = Factory.CreateApiClient();
        using var omar = Factory.CreateApiClient();
        using var laila = Factory.CreateApiClient();
        using var late = Factory.CreateApiClient();
        await sara.RegisterAsync("Sara");
        await omar.RegisterAsync("Omar");
        await laila.RegisterAsync("Laila");
        await late.RegisterAsync("Late");
        var group = await sara.CreateGroupAsync("Flat");
        var invite = await (await sara.Http.PostAsJsonAsync($"/api/groups/{group.Id}/invites", new CreateInviteRequest(null)))
            .Content.ReadFromJsonAsync<InviteDto>();

        await ApiClient.EnsureSuccess(await omar.Http.PostAsync($"/api/invites/{invite!.Token}/accept", null));
        await ApiClient.EnsureSuccess(await laila.Http.PostAsync($"/api/invites/{invite.Token}/accept", null));
        (await sara.GetAsync<GroupDto>($"/api/groups/{group.Id}")).Members.Count.ShouldBe(3);

        Factory.Clock.Advance(InviteEndpoints.Lifetime + TimeSpan.FromMinutes(1));
        (await late.Http.PostAsync($"/api/invites/{invite.Token}/accept", null)).ShouldHaveStatus(HttpStatusCode.Gone);
    }

    [Fact]
    public async Task A_tampered_token_is_refused()
    {
        using var anonymous = Factory.CreateClient();
        (await anonymous.GetAsync("/api/invites/not-a-real-token")).ShouldHaveStatus(HttpStatusCode.Gone);
    }
}
