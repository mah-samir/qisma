using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Qisma.Api.Common;
using Qisma.Api.Domain;
using Qisma.Api.Infrastructure;

namespace Qisma.Api.Features.Groups;

public sealed record CreateInviteRequest(Guid? MemberId);

public sealed record InviteDto(string Token, string Url, DateTimeOffset ExpiresAt, string? ForMember);

public sealed record InvitePreviewDto(Guid GroupId, string GroupName, string InvitedBy, string? PlaceholderName, int MemberCount, DateTimeOffset ExpiresAt);

public sealed record JoinResultDto(Guid GroupId, bool AlreadyMember);

/// <summary>
/// Invite links carry an invite id signed and time-stamped with ASP.NET Core Data Protection, so they can't be
/// guessed or edited, and expire on their own. The row in the database lets the owner
/// invite a specific placeholder ("Omar, not signed up yet") whose seat, history included, the new person claims.
/// </summary>
public static class InviteEndpoints
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);
    private const string Purpose = "Qisma.GroupInvite.v1";

    public static void MapInvites(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/groups/{groupId:guid}/invites", CreateInvite)
            .WithTags("Groups").RequireAuthorization()
            .AddEndpointFilter(new GroupAccessFilter(ownerOnly: false))
            .RequireGroupOwner()
            .RejectWhenArchived();

        var invites = app.MapGroup("/api/invites/{token}").WithTags("Invites");
        invites.MapGet("/", PreviewInvite).AllowAnonymous();
        invites.MapPost("/accept", AcceptInvite).RequireAuthorization();
    }

    private static async Task<IResult> CreateInvite(
        CreateInviteRequest request, CurrentGroup current, HttpContext context, QismaDbContext db,
        IDataProtectionProvider protection, TimeProvider clock, CancellationToken ct)
    {
        GroupMember? placeholder = null;
        if (request.MemberId is { } memberId)
        {
            placeholder = await db.Members.FirstOrDefaultAsync(
                m => m.Id == memberId && m.GroupId == current.Group.Id && m.UserId == null && m.RemovedAt == null, ct);
            if (placeholder is null)
            {
                return Problems.Unprocessable("invite.member", "Invites can only be for people in this group who haven't joined yet.");
            }
        }

        var now = clock.GetUtcNow();
        var invite = new GroupInvite
        {
            Id = Guid.CreateVersion7(), GroupId = current.Group.Id, MemberId = placeholder?.Id,
            CreatedByUserId = context.User.UserId(), CreatedAt = now, ExpiresAt = now + Lifetime,
        };
        db.Invites.Add(invite);
        await db.SaveChangesAsync(ct);

        var token = Protector(protection).Protect(invite.Id.ToString("N"), Lifetime);
        var url = $"{context.Request.Scheme}://{context.Request.Host}/join/{token}";
        return TypedResults.Ok(new InviteDto(token, url, invite.ExpiresAt, placeholder?.DisplayName));
    }

    private static async Task<IResult> PreviewInvite(
        string token, QismaDbContext db, IDataProtectionProvider protection, TimeProvider clock, CancellationToken ct)
    {
        var invite = await FindUsable(token, db, protection, clock, ct);
        if (invite is null)
        {
            return InvalidInvite();
        }

        var group = await db.Groups.AsNoTracking().Include(g => g.Members).FirstAsync(g => g.Id == invite.GroupId, ct);
        var inviter = group.Members.FirstOrDefault(m => m.UserId == invite.CreatedByUserId)?.DisplayName ?? "Someone";
        var placeholder = group.Members.FirstOrDefault(m => m.Id == invite.MemberId)?.DisplayName;
        return TypedResults.Ok(new InvitePreviewDto(
            group.Id, group.Name, inviter, placeholder, group.Members.Count(m => m.RemovedAt == null), invite.ExpiresAt));
    }

    private static async Task<IResult> AcceptInvite(
        string token, HttpContext context, QismaDbContext db, IDataProtectionProvider protection, TimeProvider clock, CancellationToken ct)
    {
        var invite = await FindUsable(token, db, protection, clock, ct);
        if (invite is null)
        {
            return InvalidInvite();
        }

        var userId = context.User.UserId();
        var existing = await db.Members.FirstOrDefaultAsync(m => m.GroupId == invite.GroupId && m.UserId == userId, ct);
        if (existing is { RemovedAt: null })
        {
            return TypedResults.Ok(new JoinResultDto(invite.GroupId, AlreadyMember: true));
        }

        var now = clock.GetUtcNow();
        var user = await db.Users.FirstAsync(u => u.Id == userId, ct);
        GroupMember member;
        if (invite.MemberId is { } placeholderId)
        {
            member = await db.Members.FirstAsync(m => m.Id == placeholderId, ct);
            if (member.UserId is not null || member.RemovedAt is not null)
            {
                return InvalidInvite();
            }

            if (existing is not null)
            {
                // A removed earlier membership would clash with the unique (group, user) index.
                existing.UserId = null;
            }

            member.UserId = userId;
        }
        else if (existing is not null)
        {
            existing.RemovedAt = null;
            member = existing;
        }
        else
        {
            var position = await db.Members.Where(m => m.GroupId == invite.GroupId).MaxAsync(m => m.Position, ct) + 1;
            member = new GroupMember
            {
                Id = Guid.CreateVersion7(), GroupId = invite.GroupId, UserId = userId, DisplayName = user.DisplayName,
                Role = MemberRole.Member, Position = position, JoinedAt = now,
            };
            db.Members.Add(member);
        }

        if (invite.MemberId is not null)
        {
            // A placeholder's seat can be claimed once; an open invite keeps working until it expires.
            invite.UsedAt = now;
        }

        ActivityLog.Record(db, invite.GroupId, member, ActivityKinds.MemberJoined, new { member = member.DisplayName, user = user.DisplayName }, now);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new JoinResultDto(invite.GroupId, AlreadyMember: false));
    }

    private static async Task<GroupInvite?> FindUsable(
        string token, QismaDbContext db, IDataProtectionProvider protection, TimeProvider clock, CancellationToken ct)
    {
        string payload;
        try
        {
            payload = Protector(protection).Unprotect(token, out _);
        }
        catch (CryptographicException)
        {
            // Tampered, signed with another key, or past its expiry.
            return null;
        }

        if (!Guid.TryParseExact(payload, "N", out var inviteId))
        {
            return null;
        }

        var invite = await db.Invites.FirstOrDefaultAsync(i => i.Id == inviteId, ct);
        var group = invite is null ? null : await db.Groups.AsNoTracking().FirstOrDefaultAsync(g => g.Id == invite.GroupId, ct);
        return invite is null || invite.UsedAt is not null || invite.ExpiresAt <= clock.GetUtcNow() || group?.ArchivedAt is not null
            ? null
            : invite;
    }

    private static ITimeLimitedDataProtector Protector(IDataProtectionProvider protection) =>
        protection.CreateProtector(Purpose).ToTimeLimitedDataProtector();

    private static ProblemHttpResult InvalidInvite() =>
        TypedResults.Problem(statusCode: StatusCodes.Status410Gone, title: "This invite link doesn't work any more",
            detail: "It may have expired or already been used. Ask for a new link.",
            extensions: new Dictionary<string, object?> { ["code"] = "invite.invalid" });
}
