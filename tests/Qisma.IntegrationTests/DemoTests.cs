using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Qisma.Api.Features.Auth;
using Qisma.Api.Features.Balances;
using Qisma.Api.Features.Demo;
using Qisma.Api.Features.Groups;
using Qisma.Api.Infrastructure;
using Qisma.IntegrationTests.Infrastructure;

namespace Qisma.IntegrationTests;

public class DemoTests(QismaApiFactory factory) : ApiTest(factory)
{
    [Fact]
    public async Task One_click_gives_a_signed_in_visitor_two_groups_with_real_balances()
    {
        using var visitor = Factory.CreateApiClient();
        await visitor.Http.GetAsync("/api/auth/session");

        var session = await (await visitor.Http.PostAsync("/api/demo", null)).Content.ReadFromJsonAsync<SessionResponse>();

        session!.User!.IsDemo.ShouldBeTrue();
        var groups = await visitor.GetAsync<List<GroupSummaryDto>>("/api/groups");
        groups.Count.ShouldBe(2);
        foreach (var group in groups)
        {
            var balances = await visitor.GetAsync<BalancesResponse>($"/api/groups/{group.Id}/balances");
            balances.Members.Sum(m => m.NetMinor).ShouldBe(0);
            balances.AllSettled.ShouldBeFalse();
        }
    }

    [Fact]
    public async Task Demo_data_is_deleted_after_a_day_and_nobody_else_is_touched()
    {
        using var visitor = Factory.CreateApiClient();
        using var sara = Factory.CreateApiClient();
        await visitor.Http.GetAsync("/api/auth/session");
        await visitor.Http.PostAsync("/api/demo", null);
        await sara.RegisterAsync("Sara");
        await sara.CreateGroupAsync("Real trip", "EGP", "Omar");
        var cleanup = new DemoCleanupService(
            Factory.Services.GetRequiredService<IServiceScopeFactory>(), Factory.Clock,
            Options.Create(new DemoOptions()), NullLogger<DemoCleanupService>.Instance);

        (await cleanup.CleanUpAsync(TestContext.Current.CancellationToken)).ShouldBe(0);
        Factory.Clock.Advance(TimeSpan.FromHours(25));
        (await cleanup.CleanUpAsync(TestContext.Current.CancellationToken)).ShouldBe(1);

        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QismaDbContext>();
        (await db.Users.CountAsync(u => u.IsDemo)).ShouldBe(0);
        (await db.Groups.Select(g => g.Name).ToListAsync()).ShouldBe(["Real trip"]);
        (await visitor.Http.GetAsync("/api/groups")).ShouldHaveStatus(HttpStatusCode.Unauthorized);
    }
}
