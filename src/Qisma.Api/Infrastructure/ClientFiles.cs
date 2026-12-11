using System.Text.RegularExpressions;
using Microsoft.Net.Http.Headers;

namespace Qisma.Api.Infrastructure;

/// <summary>
/// Caching for the Angular files when the API serves them (the single-container image). Bundles with a content hash
/// in their name are cached for a year; everything else, including index.html, the service worker and its
/// ngsw.json manifest, is revalidated every time so a new release is picked up.
/// </summary>
internal static partial class ClientFiles
{
    public static StaticFileOptions Options { get; } = new()
    {
        OnPrepareResponse = context =>
        {
            context.Context.Response.Headers[HeaderNames.CacheControl] = HashedName().IsMatch(context.File.Name)
                ? "public, max-age=31536000, immutable"
                : "no-cache";
        },
    };

    // Angular names files like main-ZLB6HWUD.js and chunk-PQ_2u3-d.js.
    [GeneratedRegex(@"-[A-Za-z0-9_-]{8}\.(js|css|woff2?)$")]
    private static partial Regex HashedName();
}
