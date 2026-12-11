using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Qisma.Api.Domain;
using Qisma.Api.Infrastructure;

namespace Qisma.Api.Common;

public static class FilterExtensions
{
    /// <summary>Runs the FluentValidation validator for the request body before the handler.</summary>
    public static RouteHandlerBuilder Validate<TRequest>(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter<ValidationFilter<TRequest>>().ProducesValidationProblem();

    /// <summary>Lets a retried create with the same Idempotency-Key header return the first response instead of saving twice.</summary>
    public static RouteHandlerBuilder Idempotent(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter<IdempotencyFilter>();

    /// <summary>Every route in the group needs the signed-in user to be a member of {groupId}.</summary>
    public static RouteGroupBuilder RequireGroupMember(this RouteGroupBuilder group) =>
        group.AddEndpointFilter(new GroupAccessFilter(ownerOnly: false));

    public static RouteHandlerBuilder RequireGroupOwner(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(new GroupAccessFilter(ownerOnly: true));

    /// <summary>Archived groups are read-only: this write answers 409 until the owner unarchives the group.</summary>
    public static RouteHandlerBuilder RejectWhenArchived(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter(async (context, next) =>
            context.HttpContext.RequestServices.GetRequiredService<CurrentGroup>().Group.ArchivedAt is null
                ? await next(context)
                : Problems.Conflict("This group is archived", "Unarchive it to make changes.", "group.archived"));
}

public sealed class ValidationFilter<TRequest>(IValidator<TRequest> validator) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.Arguments.OfType<TRequest>().FirstOrDefault();
        if (request is null)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "A request body is required");
        }

        var result = await validator.ValidateAsync(request, context.HttpContext.RequestAborted);
        return result.IsValid
            ? await next(context)
            : TypedResults.ValidationProblem(result.ToDictionary());
    }
}

/// <summary>The group the request is about and the caller's membership in it, filled in by <see cref="GroupAccessFilter"/>.</summary>
public sealed class CurrentGroup
{
    private Group? group;
    private GroupMember? member;

    public Group Group => group ?? throw new InvalidOperationException("No group for this request.");

    public GroupMember Member => member ?? throw new InvalidOperationException("No membership for this request.");

    public Currency Currency => Currency.Of(Group.CurrencyCode);

    internal void Set(Group currentGroup, GroupMember currentMember)
    {
        group = currentGroup;
        member = currentMember;
    }
}

/// <summary>
/// Access is by membership, not by role: the caller must be an active member of the group in the route.
/// Groups the caller isn't in answer 404, so group ids can't be probed.
/// </summary>
public sealed class GroupAccessFilter(bool ownerOnly) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var current = http.RequestServices.GetRequiredService<CurrentGroup>();
        if (!http.Request.RouteValues.TryGetValue("groupId", out var raw) || !Guid.TryParse(raw?.ToString(), out var groupId))
        {
            return Problems.NotFound("Group");
        }

        // An owner-only endpoint inside a member route group runs this filter twice; the second pass only checks the role.
        if (!ownerOnly || !IsLoaded(current, groupId))
        {
            var db = http.RequestServices.GetRequiredService<QismaDbContext>();
            var userId = http.User.UserId();
            var member = await db.Members
                .FirstOrDefaultAsync(m => m.GroupId == groupId && m.UserId == userId && m.RemovedAt == null, http.RequestAborted);
            var group = member is null ? null : await db.Groups.FindAsync([groupId], http.RequestAborted);
            if (member is null || group is null)
            {
                return Problems.NotFound("Group");
            }

            current.Set(group, member);
        }

        if (ownerOnly && current.Member.Role != MemberRole.Owner)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Only the group owner can do this");
        }

        return await next(context);
    }

    private static bool IsLoaded(CurrentGroup current, Guid groupId)
    {
        try
        {
            return current.Group.Id == groupId;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}

/// <summary>
/// Idempotency keys for creates. The first request with a key stores its response for 24 hours; a retry with
/// the same key and body gets that stored response back (with an Idempotent-Replayed header) and saves nothing.
/// The same key with a different body is a client bug and gets 422; a retry while the first is still running gets 409.
/// A request without the header runs normally.
/// </summary>
public sealed class IdempotencyFilter(QismaDbContext db, TimeProvider clock, IOptions<JsonOptions> json) : IEndpointFilter
{
    public const string HeaderName = "Idempotency-Key";
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var key = http.Request.Headers[HeaderName].ToString();
        if (string.IsNullOrEmpty(key))
        {
            return await next(context);
        }

        if (key.Length > 100)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Idempotency-Key is too long");
        }

        var userId = http.User.UserId();
        var hash = HashRequest(http, context.Arguments, json.Value.SerializerOptions);
        var now = clock.GetUtcNow();

        var existing = await db.IdempotencyRecords.AsNoTracking()
            .FirstOrDefaultAsync(r => r.UserId == userId && r.Key == key, http.RequestAborted);
        if (existing is not null && existing.CreatedAt > now - Lifetime)
        {
            return Replay(http, existing, hash);
        }

        if (existing is not null)
        {
            await db.IdempotencyRecords.Where(r => r.UserId == userId && r.Key == key).ExecuteDeleteAsync(http.RequestAborted);
        }

        // Claim the key first. The primary key makes a concurrent duplicate fail here instead of saving twice.
        var record = new IdempotencyRecord { UserId = userId, Key = key, RequestHash = hash, CreatedAt = now };
        var claimed = await db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO idempotency_records (user_id, key, request_hash, status_code, created_at)
             VALUES ({userId}, {key}, {hash}, 0, {now}) ON CONFLICT DO NOTHING
             """, http.RequestAborted);
        if (claimed == 0)
        {
            var winner = await db.IdempotencyRecords.AsNoTracking()
                .FirstAsync(r => r.UserId == userId && r.Key == key, http.RequestAborted);
            return Replay(http, winner, hash);
        }

        object? result;
        try
        {
            result = await next(context);
        }
        catch
        {
            await Release(userId, key);
            throw;
        }

        var status = (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK;
        if (status >= 500 || result is IResult and not IValueHttpResult and not IStatusCodeHttpResult)
        {
            await Release(userId, key);
            return result;
        }

        // Validation and rule errors are stored too: retrying the same body would fail the same way.
        record.StatusCode = status;
        record.ResponseBody = (result as IValueHttpResult)?.Value is { } value
            ? JsonSerializer.Serialize(value, value.GetType(), json.Value.SerializerOptions)
            : null;
        record.Location = LocationOf(result);
        await db.IdempotencyRecords
            .Where(r => r.UserId == userId && r.Key == key)
            .ExecuteUpdateAsync(s => s
                .SetProperty(r => r.StatusCode, record.StatusCode)
                .SetProperty(r => r.ResponseBody, record.ResponseBody)
                .SetProperty(r => r.Location, record.Location), CancellationToken.None);
        return result;
    }

    private static IResult Replay(HttpContext http, IdempotencyRecord record, string hash)
    {
        if (record.RequestHash != hash)
        {
            return Problems.Unprocessable("idempotency.mismatch",
                "This Idempotency-Key was already used with a different request. Use a new key for a new request.");
        }

        if (record.StatusCode == 0)
        {
            return Problems.Conflict("Still working on it", "The first request with this Idempotency-Key hasn't finished yet.",
                "idempotency.in_progress");
        }

        http.Response.Headers["Idempotent-Replayed"] = "true";
        if (record.Location is not null)
        {
            http.Response.Headers.Location = record.Location;
        }

        return record.ResponseBody is null
            ? TypedResults.StatusCode(record.StatusCode)
            : TypedResults.Text(record.ResponseBody, "application/json", Encoding.UTF8, record.StatusCode);
    }

    private async Task Release(Guid userId, string key) =>
        await db.IdempotencyRecords.Where(r => r.UserId == userId && r.Key == key).ExecuteDeleteAsync(CancellationToken.None);

    private static string? LocationOf(object? result) => result switch
    {
        IResult r when r.GetType().GetProperty("Location")?.GetValue(r) is string location => location,
        _ => null,
    };

    private static string HashRequest(HttpContext http, IList<object?> arguments, JsonSerializerOptions options)
    {
        var builder = new StringBuilder(http.Request.Method).Append(' ').Append(http.Request.Path);
        foreach (var argument in arguments)
        {
            if (argument is null or HttpContext or CancellationToken || argument.GetType().Namespace?.StartsWith("Qisma.Api.Features") != true)
            {
                continue;
            }

            builder.Append('|').Append(JsonSerializer.Serialize(argument, argument.GetType(), options));
        }

        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }
}
