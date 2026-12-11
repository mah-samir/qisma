using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Qisma.Api.Domain;
using Qisma.Api.Features.Auth;
using Qisma.Api.Features.Expenses;
using Qisma.Api.Features.Groups;

namespace Qisma.IntegrationTests.Infrastructure;

/// <summary>Thin helpers over HttpClient so tests read like what a user does.</summary>
public sealed class ApiClient(HttpClient http) : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public HttpClient Http { get; } = http;

    public async Task<UserDto> RegisterAsync(string name)
    {
        await Http.GetAsync("/api/auth/session");
        var response = await Http.PostAsJsonAsync("/api/auth/register",
            new RegisterRequest($"{name.ToLowerInvariant().Replace(' ', '.')}-{Guid.NewGuid():N}@example.com", "Passw0rd!", name), Json);
        await EnsureSuccess(response);
        return (await response.Content.ReadFromJsonAsync<SessionResponse>(Json))!.User!;
    }

    public async Task<GroupDto> CreateGroupAsync(string name, string currency = "EGP", params string[] members)
    {
        var response = await Http.PostAsJsonAsync("/api/groups", new CreateGroupRequest(name, currency, members), Json);
        await EnsureSuccess(response);
        return (await response.Content.ReadFromJsonAsync<GroupDto>(Json))!;
    }

    public async Task<HttpResponseMessage> AddExpenseAsync(Guid groupId, SaveExpenseRequest request, string? idempotencyKey = null)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/groups/{groupId}/expenses") { Content = JsonContent.Create(request, options: Json) };
        if (idempotencyKey is not null)
        {
            message.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        return await Http.SendAsync(message);
    }

    public async Task<ExpenseDto> AddExpenseOkAsync(Guid groupId, SaveExpenseRequest request)
    {
        var response = await AddExpenseAsync(groupId, request);
        await EnsureSuccess(response);
        return (await response.Content.ReadFromJsonAsync<ExpenseDto>(Json))!;
    }

    public async Task<HttpResponseMessage> PutAsync<T>(string url, T body, string? etag)
    {
        using var message = new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(body, options: Json) };
        if (etag is not null)
        {
            message.Headers.IfMatch.Add(EntityTagHeaderValue.Parse(etag));
        }

        return await Http.SendAsync(message);
    }

    public async Task<T> GetAsync<T>(string url)
    {
        var response = await Http.GetAsync(url);
        await EnsureSuccess(response);
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }

    public static SaveExpenseRequest Expense(
        string description, decimal amount, Guid paidBy, IEnumerable<Guid> splitWith, SplitType type = SplitType.Equal,
        string currency = "EGP", decimal? rate = null, decimal[]? values = null, string category = "food") =>
        new(description, category, new DateOnly(2026, 12, 1), paidBy, amount, currency, rate, type,
            splitWith.Select((m, i) => new SplitPartRequest(m, values?[i] ?? 1)).ToList());

    public static async Task EnsureSuccess(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException($"{(int)response.StatusCode} {response.StatusCode}: {await response.Content.ReadAsStringAsync()}",
                null, response.StatusCode);
        }
    }

    public static async Task<JsonElement> ProblemAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    public void Dispose() => Http.Dispose();
}

public static class HttpStatusExtensions
{
    public static void ShouldHaveStatus(this HttpResponseMessage response, HttpStatusCode expected) =>
        response.StatusCode.ShouldBe(expected, response.Content.ReadAsStringAsync().GetAwaiter().GetResult());
}
