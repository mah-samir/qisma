using System.Net;
using System.Net.Http.Json;
using Qisma.Api.Features.Auth;
using Qisma.IntegrationTests.Infrastructure;

namespace Qisma.IntegrationTests;

public class AuthTests(QismaApiFactory factory) : ApiTest(factory)
{
    [Fact]
    public async Task Register_signs_in_with_a_cookie_and_session_shows_the_user()
    {
        using var client = Factory.CreateApiClient();
        var user = await client.RegisterAsync("Sara");

        var session = await client.GetAsync<SessionResponse>("/api/auth/session");
        session.User.ShouldNotBeNull().Id.ShouldBe(user.Id);
        session.GoogleEnabled.ShouldBeFalse();
    }

    [Fact]
    public async Task Auth_cookie_is_HttpOnly_and_SameSite_Lax()
    {
        using var raw = Factory.CreateClient(new() { HandleCookies = false });
        var session = await raw.GetAsync("/api/auth/session");
        var xsrf = session.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("XSRF-TOKEN=")).Split(';')[0]["XSRF-TOKEN=".Length..];
        var af = session.Headers.GetValues("Set-Cookie").First(c => c.StartsWith("qisma.af=")).Split(';')[0];

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/register")
        {
            Content = JsonContent.Create(new RegisterRequest("cookie@example.com", "Passw0rd!", "Cookie")),
        };
        request.Headers.Add("X-XSRF-TOKEN", Uri.UnescapeDataString(xsrf));
        request.Headers.Add("Cookie", af);
        var response = await raw.SendAsync(request);

        response.ShouldHaveStatus(HttpStatusCode.OK);
        var auth = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("qisma.auth="));
        auth.ShouldContain("httponly", Case.Insensitive);
        auth.ShouldContain("samesite=lax", Case.Insensitive);
    }

    [Fact]
    public async Task Writes_without_the_antiforgery_header_are_refused()
    {
        var handler = new XsrfHandler { Enabled = false };
        using var http = Factory.CreateDefaultClient(new Uri("http://localhost"), handler, new Microsoft.AspNetCore.Mvc.Testing.Handlers.CookieContainerHandler());
        await http.GetAsync("/api/auth/session");

        var response = await http.PostAsJsonAsync("/api/auth/register", new RegisterRequest("x@example.com", "Passw0rd!", "X"));

        response.ShouldHaveStatus(HttpStatusCode.BadRequest);
        (await ApiClient.ProblemAsync(response)).GetProperty("code").GetString().ShouldBe("antiforgery");
    }

    [Fact]
    public async Task Login_with_a_wrong_password_is_401_and_the_right_one_works()
    {
        using var client = Factory.CreateApiClient();
        await client.Http.GetAsync("/api/auth/session");
        await ApiClient.EnsureSuccess(await client.Http.PostAsJsonAsync("/api/auth/register", new RegisterRequest("omar@example.com", "Passw0rd!", "Omar")));
        await ApiClient.EnsureSuccess(await client.Http.PostAsync("/api/auth/logout", null));

        (await client.Http.PostAsJsonAsync("/api/auth/login", new LoginRequest("omar@example.com", "wrong-password")))
            .ShouldHaveStatus(HttpStatusCode.Unauthorized);
        var ok = await client.Http.PostAsJsonAsync("/api/auth/login", new LoginRequest("omar@example.com", "Passw0rd!"));
        ok.ShouldHaveStatus(HttpStatusCode.OK);
        (await client.GetAsync<SessionResponse>("/api/auth/session")).User!.DisplayName.ShouldBe("Omar");
    }

    [Fact]
    public async Task Logout_ends_the_session()
    {
        using var client = Factory.CreateApiClient();
        await client.RegisterAsync("Laila");
        (await client.Http.PostAsync("/api/auth/logout", null)).ShouldHaveStatus(HttpStatusCode.NoContent);

        (await client.GetAsync<SessionResponse>("/api/auth/session")).User.ShouldBeNull();
        (await client.Http.GetAsync("/api/groups")).ShouldHaveStatus(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Weak_password_is_a_validation_problem()
    {
        using var client = Factory.CreateApiClient();
        await client.Http.GetAsync("/api/auth/session");
        var response = await client.Http.PostAsJsonAsync("/api/auth/register", new RegisterRequest("weak@example.com", "short", "Weak"));
        response.ShouldHaveStatus(HttpStatusCode.BadRequest);
        (await ApiClient.ProblemAsync(response)).GetProperty("errors").TryGetProperty("Password", out _).ShouldBeTrue();
    }

    [Fact]
    public async Task Google_sign_in_is_off_without_keys() =>
        (await Factory.CreateClient().GetAsync("/api/auth/google")).ShouldHaveStatus(HttpStatusCode.NotFound);
}
