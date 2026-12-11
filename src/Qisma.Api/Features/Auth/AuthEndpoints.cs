using System.Security.Claims;
using FluentValidation;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Qisma.Api.Common;
using Qisma.Api.Domain;

namespace Qisma.Api.Features.Auth;

public sealed record UserDto(Guid Id, string Email, string DisplayName, bool IsDemo);

public sealed record SessionResponse(UserDto? User, bool GoogleEnabled);

public sealed record RegisterRequest(string Email, string Password, string DisplayName);

public sealed record LoginRequest(string Email, string Password);

public sealed class RegisterValidator : AbstractValidator<RegisterRequest>
{
    public RegisterValidator()
    {
        RuleFor(r => r.Email).NotEmpty().EmailAddress().MaximumLength(254);
        RuleFor(r => r.Password).NotEmpty().MinimumLength(8).MaximumLength(100);
        RuleFor(r => r.DisplayName).NotEmpty().MaximumLength(60);
    }
}

public sealed class LoginValidator : AbstractValidator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(r => r.Email).NotEmpty();
        RuleFor(r => r.Password).NotEmpty();
    }
}

public sealed class GoogleAuthOptions
{
    public string? ClientId { get; set; }

    public string? ClientSecret { get; set; }

    public bool Enabled => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);
}

public static class AuthEndpoints
{
    public const string LoginRateLimit = "auth";

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth").WithTags("Auth");

        auth.MapGet("/session", GetSession).AllowAnonymous();
        auth.MapPost("/register", Register).AllowAnonymous().Validate<RegisterRequest>().RequireRateLimiting(LoginRateLimit);
        auth.MapPost("/login", Login).AllowAnonymous().Validate<LoginRequest>().RequireRateLimiting(LoginRateLimit);
        auth.MapPost("/logout", Logout).AllowAnonymous();
        auth.MapGet("/google", GoogleChallenge).AllowAnonymous();
        auth.MapGet("/google/callback", GoogleCallback).AllowAnonymous();
    }

    /// <summary>Who is signed in, if anyone. Also hands out the antiforgery token the app needs for writes.</summary>
    private static async Task<Ok<SessionResponse>> GetSession(
        HttpContext context, UserManager<AppUser> users, IOptions<GoogleAuthOptions> google)
    {
        AntiforgeryTokens.Issue(context);
        var user = context.User.Identity?.IsAuthenticated == true ? await users.GetUserAsync(context.User) : null;
        return TypedResults.Ok(new SessionResponse(user is null ? null : ToDto(user), google.Value.Enabled));
    }

    private static async Task<Results<Ok<SessionResponse>, ValidationProblem>> Register(
        RegisterRequest request, HttpContext context, UserManager<AppUser> users, SignInManager<AppUser> signIn,
        TimeProvider clock, IOptions<GoogleAuthOptions> google)
    {
        var user = new AppUser
        {
            Id = Guid.CreateVersion7(),
            UserName = request.Email.Trim(),
            Email = request.Email.Trim(),
            DisplayName = request.DisplayName.Trim(),
            CreatedAt = clock.GetUtcNow(),
        };

        var result = await users.CreateAsync(user, request.Password);
        if (!result.Succeeded)
        {
            return TypedResults.ValidationProblem(result.Errors
                .GroupBy(e => e.Code.Contains("Password", StringComparison.Ordinal) ? "password" : "email")
                .ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray()));
        }

        await SignInAndRefreshToken(context, signIn, user);
        return TypedResults.Ok(new SessionResponse(ToDto(user), google.Value.Enabled));
    }

    private static async Task<Results<Ok<SessionResponse>, ProblemHttpResult>> Login(
        LoginRequest request, HttpContext context, UserManager<AppUser> users, SignInManager<AppUser> signIn,
        IOptions<GoogleAuthOptions> google)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim());
        if (user is null || user.IsDemo)
        {
            return InvalidLogin();
        }

        var result = await signIn.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (result.IsLockedOut)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status429TooManyRequests,
                title: "Too many attempts", detail: "This account is locked for a few minutes. Try again later.");
        }

        if (!result.Succeeded)
        {
            return InvalidLogin();
        }

        await SignInAndRefreshToken(context, signIn, user);
        return TypedResults.Ok(new SessionResponse(ToDto(user), google.Value.Enabled));
    }

    private static async Task<NoContent> Logout(HttpContext context, SignInManager<AppUser> signIn)
    {
        await signIn.SignOutAsync();
        context.User = new ClaimsPrincipal(new ClaimsIdentity());
        AntiforgeryTokens.Issue(context);
        return TypedResults.NoContent();
    }

    /// <summary>Starts Google sign-in. Only available when Google keys are configured; the app hides the button otherwise.</summary>
    private static Results<ChallengeHttpResult, NotFound> GoogleChallenge(
        string? returnUrl, SignInManager<AppUser> signIn, IOptions<GoogleAuthOptions> google)
    {
        if (!google.Value.Enabled)
        {
            return TypedResults.NotFound();
        }

        var redirect = $"/api/auth/google/callback?returnUrl={Uri.EscapeDataString(LocalPath(returnUrl))}";
        var properties = signIn.ConfigureExternalAuthenticationProperties("Google", redirect);
        return TypedResults.Challenge(properties, ["Google"]);
    }

    private static async Task<RedirectHttpResult> GoogleCallback(
        string? returnUrl, HttpContext context, UserManager<AppUser> users, SignInManager<AppUser> signIn, TimeProvider clock)
    {
        var target = LocalPath(returnUrl);
        var info = await signIn.GetExternalLoginInfoAsync();
        if (info is null)
        {
            return TypedResults.LocalRedirect("/login?error=google");
        }

        var existing = await signIn.ExternalLoginSignInAsync(info.LoginProvider, info.ProviderKey, isPersistent: true, bypassTwoFactor: true);
        if (existing.Succeeded)
        {
            await context.SignOutAsync(IdentityConstants.ExternalScheme);
            return TypedResults.LocalRedirect(target);
        }

        var email = info.Principal.FindFirstValue(ClaimTypes.Email);
        var emailVerified = info.Principal.FindFirstValue("email_verified") is null or "true" or "True";
        if (string.IsNullOrEmpty(email) || !emailVerified)
        {
            return TypedResults.LocalRedirect("/login?error=google-email");
        }

        // Sign-up doesn't verify email addresses, so an existing password account with this address may not belong to
        // this person. Linking it would let whoever registered it first keep a way in, so it's refused instead.
        var user = await users.FindByEmailAsync(email);
        if (user is { EmailConfirmed: false } || user is { IsDemo: true })
        {
            return TypedResults.LocalRedirect("/login?error=google-exists");
        }

        if (user is null)
        {
            user = new AppUser
            {
                Id = Guid.CreateVersion7(),
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                DisplayName = info.Principal.FindFirstValue(ClaimTypes.GivenName)
                    ?? info.Principal.FindFirstValue(ClaimTypes.Name) ?? email.Split('@')[0],
                CreatedAt = clock.GetUtcNow(),
            };
            if (!(await users.CreateAsync(user)).Succeeded)
            {
                return TypedResults.LocalRedirect("/login?error=google");
            }
        }

        await users.AddLoginAsync(user, info);
        await context.SignOutAsync(IdentityConstants.ExternalScheme);
        await signIn.SignInAsync(user, isPersistent: true);
        return TypedResults.LocalRedirect(target);
    }

    internal static async Task SignInAndRefreshToken(HttpContext context, SignInManager<AppUser> signIn, AppUser user)
    {
        await signIn.SignInAsync(user, isPersistent: true);
        // Antiforgery tokens are tied to the user, so the one issued while signed out stops working now.
        context.User = await signIn.CreateUserPrincipalAsync(user);
        AntiforgeryTokens.Issue(context);
    }

    internal static UserDto ToDto(AppUser user) => new(user.Id, user.Email ?? string.Empty, user.DisplayName, user.IsDemo);

    private static ProblemHttpResult InvalidLogin() =>
        TypedResults.Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Wrong email or password");

    private static string LocalPath(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal)
            && !returnUrl.StartsWith("/\\", StringComparison.Ordinal)
            ? returnUrl
            : "/";
}
