using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using FluentValidation;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;
using Qisma.Api.Common;
using Qisma.Api.Domain;
using Qisma.Api.Features.Auth;
using Qisma.Api.Features.Balances;
using Qisma.Api.Features.Demo;
using Qisma.Api.Features.Expenses;
using Qisma.Api.Features.Groups;
using Qisma.Api.Features.Rates;
using Qisma.Api.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults(ExpenseMetrics.MeterName);
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddNpgsql());

// ---- Data ----
var connectionString = builder.Configuration.GetConnectionString("qisma")
    ?? throw new InvalidOperationException("Set the ConnectionStrings:qisma connection string (the Aspire AppHost does it for you).");
builder.Services.AddDbContext<QismaDbContext>(options => options
    .UseNpgsql(connectionString, npgsql => npgsql.EnableRetryOnFailure(3))
    .UseSnakeCaseNamingConvention());
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: [Extensions.ReadyTag]);

// ---- Accounts: ASP.NET Core Identity with cookies (same origin as the Angular app), Google when keys are set ----
builder.Services.AddDataProtection().PersistKeysToDbContext<QismaDbContext>().SetApplicationName("Qisma");
builder.Services.Configure<GoogleAuthOptions>(builder.Configuration.GetSection("Authentication:Google"));
var google = builder.Configuration.GetSection("Authentication:Google").Get<GoogleAuthOptions>() ?? new GoogleAuthOptions();

builder.Services
    .AddIdentityCore<AppUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        // The user name is the e-mail address, which is already validated; Identity's
        // default character list would reject valid addresses such as o'brien@...
        options.User.AllowedUserNameCharacters = string.Empty;
        options.Password.RequiredLength = 8;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequireUppercase = false;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
    })
    .AddEntityFrameworkStores<QismaDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

var authentication = builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme);
authentication.AddIdentityCookies(cookies => cookies.ApplicationCookie?.Configure(options =>
{
    options.Cookie.Name = "qisma.auth";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromDays(14);
    options.SlidingExpiration = true;
    // An API answers 401/403; it never redirects to a login page.
    options.Events.OnRedirectToLogin = context => WriteStatus(context.Response, StatusCodes.Status401Unauthorized);
    options.Events.OnRedirectToAccessDenied = context => WriteStatus(context.Response, StatusCodes.Status403Forbidden);
}));
if (google.Enabled)
{
    authentication.AddGoogle(options =>
    {
        options.ClientId = google.ClientId!;
        options.ClientSecret = google.ClientSecret!;
        options.SignInScheme = IdentityConstants.ExternalScheme;
        options.CallbackPath = "/signin-google";
    });
}

builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = AntiforgeryTokens.HeaderName;
    options.Cookie.Name = "qisma.af";
    options.Cookie.SameSite = SameSiteMode.Strict;
});

// ---- Abuse limits: login/register and demo sandboxes, per client IP ----
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy(AuthEndpoints.LoginRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("RateLimits:AuthPerMinute", 10),
            Window = TimeSpan.FromMinutes(1),
        }));
    options.AddPolicy(DemoEndpoints.RateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("RateLimits:DemosPerHour", 10),
            Window = TimeSpan.FromHours(1),
        }));
    options.OnRejected = async (context, ct) =>
    {
        await context.HttpContext.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context.HttpContext,
            ProblemDetails = { Status = StatusCodes.Status429TooManyRequests, Title = "Too many requests", Detail = "Wait a minute and try again." },
        });
    };
});

// ---- API plumbing ----
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ProblemExceptionHandler>();
builder.Services.AddOpenApi();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
builder.Services.AddValidatorsFromAssemblyContaining<Program>();
builder.Services.AddScoped<CurrentGroup>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ExpenseMetrics>();

// ---- Exchange rates: typed HttpClient with retries, timeouts and a circuit breaker, cached with HybridCache ----
builder.Services.AddHybridCache();
builder.Services
    .AddHttpClient<ExchangeRateClient>(http =>
        http.BaseAddress = new Uri(builder.Configuration["ExchangeRates:BaseUrl"] ?? ExchangeRateClient.DefaultBaseAddress))
    .AddStandardResilienceHandler();
builder.Services.AddScoped<ExchangeRateService>();

// ---- Demo sandboxes ----
builder.Services.Configure<DemoOptions>(builder.Configuration.GetSection("Demo"));
builder.Services.AddSingleton<DemoCleanupService>();
if (builder.Configuration.GetValue("Demo:CleanupEnabled", true))
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<DemoCleanupService>());
}

var app = builder.Build();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    await DatabaseInitializer.MigrateAsync(app.Services, app.Logger);
}

app.UseExceptionHandler();
app.UseStatusCodePages();

// The single-container image puts the built Angular app in wwwroot and the API serves it: one origin, so the
// auth cookie stays SameSite and no CORS is needed.
var serveClient = app.Environment.WebRootFileProvider.GetFileInfo("index.html").Exists;
if (serveClient)
{
    app.UseStaticFiles(ClientFiles.Options);
}

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgeryForApi();
app.UseRateLimiter();

app.MapOpenApi();
app.MapScalarApiReference(options => options.WithTitle("Qisma API"));
app.MapDefaultEndpoints();

app.MapAuth();
app.MapDemo();
app.MapGroups();
app.MapInvites();
app.MapExpenses();
app.MapBalances();
app.MapRates();

if (serveClient)
{
    // Unknown API paths stay 404s; any other path that isn't a file is an Angular route.
    app.MapFallback("/api/{**path}", () => Results.NotFound());
    app.MapFallbackToFile("{*path:nonfile}", "index.html", ClientFiles.Options);
}

app.Run();

static Task WriteStatus(HttpResponse response, int status)
{
    response.StatusCode = status;
    return Task.CompletedTask;
}

/// <summary>Exposed so integration tests can start the app with WebApplicationFactory.</summary>
public partial class Program;

internal sealed class DatabaseHealthCheck(QismaDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Can't reach Postgres.");
}
