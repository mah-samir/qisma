using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Qisma.Api.Domain;
using Qisma.Api.Infrastructure;

namespace Qisma.Api.Features.Rates;

public sealed record RateQuote(string From, string To, decimal Rate, DateTimeOffset AsOf, string Source);

public sealed record CurrencyDto(string Code, int MinorDigits);

/// <summary>
/// Typed client for ExchangeRate-API's open access endpoint (no key, updated once a day).
/// Retries, timeouts and the circuit breaker come from the standard resilience handler set up in Program.cs.
/// </summary>
public sealed class ExchangeRateClient(HttpClient http)
{
    public const string DefaultBaseAddress = "https://open.er-api.com/";

    public async Task<LatestRates> GetLatestAsync(string baseCurrency, CancellationToken cancellationToken)
    {
        var response = await http.GetFromJsonAsync<LatestRates>($"v6/latest/{baseCurrency}", cancellationToken);
        return response is { Result: "success" } && response.Rates.Count > 0
            ? response
            : throw new HttpRequestException($"The rates service didn't return rates for {baseCurrency}.");
    }

    public sealed record LatestRates(
        [property: JsonPropertyName("result")] string Result,
        [property: JsonPropertyName("base_code")] string BaseCode,
        [property: JsonPropertyName("time_last_update_unix")] long LastUpdateUnix,
        [property: JsonPropertyName("rates")] Dictionary<string, decimal> Rates);
}

/// <summary>
/// Suggested exchange rates. Each base currency's table is cached for an hour (the provider updates daily and asks
/// clients not to call more often), stored in Postgres as a fallback, and when both the call and the store fail
/// the app asks the user to type the rate.
/// </summary>
public sealed class ExchangeRateService(
    ExchangeRateClient client, HybridCache cache, QismaDbContext db, ILogger<ExchangeRateService> logger)
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromHours(1);

    public async Task<RateQuote?> GetRateAsync(string from, string to, CancellationToken cancellationToken)
    {
        from = from.ToUpperInvariant();
        to = to.ToUpperInvariant();
        if (from == to)
        {
            return new RateQuote(from, to, 1m, DateTimeOffset.UnixEpoch, "same");
        }

        try
        {
            var table = await cache.GetOrCreateAsync(
                $"rates:{from}",
                async ct => await FetchAndStoreAsync(from, ct),
                new HybridCacheEntryOptions { Expiration = CacheFor, LocalCacheExpiration = CacheFor },
                cancellationToken: cancellationToken);
            if (table.Rates.TryGetValue(to, out var live))
            {
                return new RateQuote(from, to, live, table.AsOf, "live");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or TimeoutException
                                       or Polly.CircuitBreaker.BrokenCircuitException or System.Text.Json.JsonException)
        {
            logger.LogWarning(ex, "Exchange rates for {From} are unavailable; using the last stored rate", from);
        }

        var stored = await db.ExchangeRates.AsNoTracking()
            .FirstOrDefaultAsync(r => r.BaseCurrency == from && r.QuoteCurrency == to, cancellationToken);
        return stored is null ? null : new RateQuote(from, to, stored.Rate, stored.AsOf, "stored");
    }

    private async Task<CachedTable> FetchAndStoreAsync(string from, CancellationToken cancellationToken)
    {
        var latest = await client.GetLatestAsync(from, cancellationToken);
        var asOf = DateTimeOffset.FromUnixTimeSeconds(latest.LastUpdateUnix);
        var rates = latest.Rates
            .Where(r => Currency.IsSupported(r.Key) && r.Value > 0)
            .ToDictionary(r => r.Key.ToUpperInvariant(), r => decimal.Round(r.Value, 8));

        foreach (var (quote, rate) in rates.Where(r => r.Key != from))
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                 INSERT INTO exchange_rates (base_currency, quote_currency, rate, as_of) VALUES ({from}, {quote}, {rate}, {asOf})
                 ON CONFLICT (base_currency, quote_currency) DO UPDATE SET rate = excluded.rate, as_of = excluded.as_of
                 """, cancellationToken);
        }

        return new CachedTable(rates, asOf);
    }

    public sealed record CachedTable(Dictionary<string, decimal> Rates, DateTimeOffset AsOf);
}

public static class RateEndpoints
{
    public static void MapRates(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/currencies", () => TypedResults.Ok(
                Currency.All.OrderBy(c => c.Code).Select(c => new CurrencyDto(c.Code, c.MinorDigits)).ToList()))
            .WithTags("Rates").AllowAnonymous();

        app.MapGet("/api/rates", GetRate).WithTags("Rates").RequireAuthorization();
    }

    private static async Task<Results<Ok<RateQuote>, ProblemHttpResult>> GetRate(
        string from, string to, ExchangeRateService rates, CancellationToken ct)
    {
        if (!Currency.IsSupported(from) || !Currency.IsSupported(to))
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unsupported currency");
        }

        var quote = await rates.GetRateAsync(from, to, ct);
        return quote is null
            ? TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, title: "No exchange rate right now",
                detail: "Type the rate you used instead.", extensions: new Dictionary<string, object?> { ["code"] = "rate.unavailable" })
            : TypedResults.Ok(quote);
    }
}
