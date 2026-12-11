using Microsoft.AspNetCore.Antiforgery;

namespace Qisma.Api.Common;

/// <summary>
/// Cookie auth needs CSRF protection. The API hands out a request token in a readable XSRF-TOKEN cookie, Angular's
/// HttpClient copies it into the X-XSRF-TOKEN header on every write, and this middleware checks it on every
/// unsafe /api request. A cross-site form can send the auth cookie but can't read the token.
/// </summary>
public static class AntiforgeryTokens
{
    public const string CookieName = "XSRF-TOKEN";
    public const string HeaderName = "X-XSRF-TOKEN";

    /// <summary>Issues a fresh token for the current user (tokens are tied to who is signed in).</summary>
    public static void Issue(HttpContext context)
    {
        var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
        var tokens = antiforgery.GetAndStoreTokens(context);
        context.Response.Cookies.Append(CookieName, tokens.RequestToken!, new CookieOptions
        {
            HttpOnly = false, // Angular has to read it.
            SameSite = SameSiteMode.Strict,
            Secure = context.Request.IsHttps,
            Path = "/",
        });
    }

    public static IApplicationBuilder UseAntiforgeryForApi(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            var method = context.Request.Method;
            var unsafeMethod = !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));
            if (unsafeMethod && context.Request.Path.StartsWithSegments("/api"))
            {
                var antiforgery = context.RequestServices.GetRequiredService<IAntiforgery>();
                if (!await antiforgery.IsRequestValidAsync(context))
                {
                    context.Response.StatusCode = StatusCodes.Status400BadRequest;
                    await context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
                    {
                        HttpContext = context,
                        ProblemDetails =
                        {
                            Status = StatusCodes.Status400BadRequest,
                            Title = "Missing or invalid antiforgery token",
                            Detail = "Reload the page and try again.",
                            Extensions = { ["code"] = "antiforgery" },
                        },
                    });
                    return;
                }
            }

            await next(context);
        });
}
