using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Qisma.Api.Features.Rates;
using Respawn;
using Testcontainers.PostgreSql;

namespace Qisma.IntegrationTests.Infrastructure;

/// <summary>
/// Starts the real API against a real Postgres in Docker (Testcontainers), once for the whole test run.
/// Respawn empties the tables between tests, which is much faster than a new database each time.
/// The exchange rates API is replaced with <see cref="FakeRatesHandler"/> and the clock with a FakeTimeProvider.
/// </summary>
public sealed class QismaApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private Respawner? respawner;

    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public FakeRatesHandler Rates { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await postgres.StartAsync();
        // Building the server runs the migrations.
        _ = Server;
        await using var connection = new NpgsqlConnection(postgres.GetConnectionString());
        await connection.OpenAsync();
        respawner = await Respawner.CreateAsync(connection, new RespawnerOptions
        {
            DbAdapter = DbAdapter.Postgres,
            SchemasToInclude = ["public"],
            TablesToIgnore = ["__EFMigrationsHistory", "data_protection_keys"],
        });
    }

    public async Task ResetAsync()
    {
        await using var connection = new NpgsqlConnection(postgres.GetConnectionString());
        await connection.OpenAsync();
        await respawner!.ResetAsync(connection);
        Rates.Reset();
        await ResetCachedRatesAsync();
    }

    public async Task ResetCachedRatesAsync()
    {
        var cache = Services.GetRequiredService<HybridCache>();
        foreach (var code in FakeRatesHandler.UsdRates.Keys)
        {
            await cache.RemoveAsync($"rates:{code}");
        }
    }

    /// <summary>A client that keeps cookies and sends the antiforgery header on writes, as Angular's HttpClient does.</summary>
    public ApiClient CreateApiClient() =>
        new(CreateDefaultClient(new Uri("http://localhost"), new XsrfHandler(), new CookieContainerHandler()));

    public new async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await postgres.DisposeAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:qisma", postgres.GetConnectionString());
        builder.UseSetting("RateLimits:AuthPerMinute", "1000");
        builder.UseSetting("RateLimits:DemosPerHour", "1000");
        builder.UseSetting("Demo:CleanupEnabled", "false");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddHttpClient<ExchangeRateClient>().ConfigurePrimaryHttpMessageHandler(() => Rates);
        });
    }
}

[CollectionDefinition(Name)]
public sealed class ApiCollection : ICollectionFixture<QismaApiFactory>
{
    public const string Name = "api";
}

/// <summary>Base class: a clean database before every test.</summary>
[Collection(ApiCollection.Name)]
public abstract class ApiTest(QismaApiFactory factory) : IAsyncLifetime
{
    protected QismaApiFactory Factory { get; } = factory;

    public async ValueTask InitializeAsync() => await Factory.ResetAsync();

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>Copies the XSRF-TOKEN cookie into the X-XSRF-TOKEN header on writes, like Angular does.</summary>
public sealed class XsrfHandler : DelegatingHandler
{
    private string? token;

    public bool Enabled { get; set; } = true;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Enabled && token is not null && request.Method != HttpMethod.Get && request.Method != HttpMethod.Head)
        {
            request.Headers.TryAddWithoutValidation("X-XSRF-TOKEN", token);
        }

        var response = await base.SendAsync(request, cancellationToken);
        if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
        {
            foreach (var cookie in cookies.Where(c => c.StartsWith("XSRF-TOKEN=", StringComparison.Ordinal)))
            {
                token = Uri.UnescapeDataString(cookie["XSRF-TOKEN=".Length..].Split(';')[0]);
            }
        }

        return response;
    }
}

/// <summary>Stands in for open.er-api.com: answers with fixed rates, or fails when told to.</summary>
public sealed class FakeRatesHandler : HttpMessageHandler
{
    public static readonly Dictionary<string, decimal> UsdRates = new() { ["USD"] = 1m, ["EGP"] = 48.25m, ["SAR"] = 3.75m, ["EUR"] = 0.92m };

    public bool Failing { get; set; }

    public int Calls { get; private set; }

    public void Reset()
    {
        Failing = false;
        Calls = 0;
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        var baseCode = request.RequestUri!.Segments[^1].ToUpperInvariant();
        if (Failing || baseCode != "USD")
        {
            // 404 isn't retried by the resilience handler, which keeps failing tests fast.
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        var rates = string.Join(",", UsdRates.Select(r => $"\"{r.Key}\":{r.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        var json = "{\"result\":\"success\",\"base_code\":\"USD\",\"time_last_update_unix\":1765411201,\"rates\":{" + rates + "}}";
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }
}
