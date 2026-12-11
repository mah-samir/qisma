using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Qisma.Api.Common;
using Qisma.Api.Domain;
using Qisma.Api.Features.Balances;
using Qisma.Api.Infrastructure;

namespace Qisma.Api.Features.Groups;

public sealed record MemberDto(Guid Id, string DisplayName, MemberRole Role, bool IsPlaceholder, bool IsMe, bool Removed);

public sealed record GroupDto(
    Guid Id, string Name, string CurrencyCode, bool Archived, Guid MyMemberId, MemberRole MyRole, IReadOnlyList<MemberDto> Members);

public sealed record GroupSummaryDto(
    Guid Id, string Name, string CurrencyCode, bool Archived, int MemberCount, long MyBalanceMinor, DateTimeOffset CreatedAt);

public sealed record CreateGroupRequest(string Name, string CurrencyCode, IReadOnlyList<string>? Members);

public sealed record UpdateGroupRequest(string Name, string CurrencyCode);

public sealed record AddMemberRequest(string DisplayName);

public sealed class CreateGroupValidator : AbstractValidator<CreateGroupRequest>
{
    public CreateGroupValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(80);
        RuleFor(r => r.CurrencyCode).Must(Currency.IsSupported).WithMessage("Pick a supported currency.");
        RuleFor(r => r.Members).Must(m => m is null || m.Count <= 30).WithMessage("A group can start with at most 30 people.");
        RuleForEach(r => r.Members).NotEmpty().MaximumLength(60);
    }
}

public sealed class UpdateGroupValidator : AbstractValidator<UpdateGroupRequest>
{
    public UpdateGroupValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(80);
        RuleFor(r => r.CurrencyCode).Must(Currency.IsSupported).WithMessage("Pick a supported currency.");
    }
}

public sealed class AddMemberValidator : AbstractValidator<AddMemberRequest>
{
    public AddMemberValidator() => RuleFor(r => r.DisplayName).NotEmpty().MaximumLength(60);
}

public static class GroupEndpoints
{
    public static void MapGroups(this IEndpointRouteBuilder app)
    {
        var groups = app.MapGroup("/api/groups").WithTags("Groups").RequireAuthorization();
        groups.MapGet("/", ListGroups);
        groups.MapPost("/", CreateGroup).Validate<CreateGroupRequest>();

        var group = groups.MapGroup("/{groupId:guid}").RequireGroupMember();
        group.MapGet("/", GetGroup).WithName("GetGroup");
        group.MapPut("/", UpdateGroup).RequireGroupOwner().Validate<UpdateGroupRequest>();
        group.MapPost("/archive", (CurrentGroup current, QismaDbContext db, TimeProvider clock, HttpContext context, CancellationToken ct) =>
            SetArchived(current, db, clock, context, archived: true, ct)).RequireGroupOwner();
        group.MapPost("/unarchive", (CurrentGroup current, QismaDbContext db, TimeProvider clock, HttpContext context, CancellationToken ct) =>
            SetArchived(current, db, clock, context, archived: false, ct)).RequireGroupOwner();
        group.MapPost("/members", AddMember).RequireGroupOwner().RejectWhenArchived().Validate<AddMemberRequest>();
        group.MapDelete("/members/{memberId:guid}", RemoveMember).RequireGroupOwner().RejectWhenArchived();
    }

    private static async Task<Ok<List<GroupSummaryDto>>> ListGroups(HttpContext context, QismaDbContext db, CancellationToken ct)
    {
        var userId = context.User.UserId();
        var mine = await db.Members.AsNoTracking()
            .Where(m => m.UserId == userId && m.RemovedAt == null)
            .Select(m => new { m.Id, m.GroupId })
            .ToListAsync(ct);
        var groupIds = mine.Select(m => m.GroupId).ToList();

        var groups = await db.Groups.AsNoTracking()
            .Where(g => groupIds.Contains(g.Id))
            .Select(g => new { g.Id, g.Name, g.CurrencyCode, g.ArchivedAt, g.CreatedAt, Count = g.Members.Count(m => m.RemovedAt == null) })
            .ToListAsync(ct);
        var balances = await Ledger.BalancesAsync(db, groupIds, ct);

        var result = groups
            .Select(g =>
            {
                var myId = mine.First(m => m.GroupId == g.Id).Id;
                var myBalance = balances.GetValueOrDefault(g.Id)?.FirstOrDefault(b => b.MemberId == myId)?.Net ?? 0;
                return new GroupSummaryDto(g.Id, g.Name, g.CurrencyCode, g.ArchivedAt is not null, g.Count, myBalance, g.CreatedAt);
            })
            .OrderBy(g => g.Archived)
            .ThenByDescending(g => g.CreatedAt)
            .ToList();
        return TypedResults.Ok(result);
    }

    private static async Task<CreatedAtRoute<GroupDto>> CreateGroup(
        CreateGroupRequest request, HttpContext context, QismaDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var userId = context.User.UserId();
        var user = await db.Users.FirstAsync(u => u.Id == userId, ct);

        var group = new Group { Id = Guid.CreateVersion7(), Name = request.Name.Trim(), CurrencyCode = request.CurrencyCode.ToUpperInvariant(), CreatedAt = now };
        var owner = new GroupMember
        {
            Id = Guid.CreateVersion7(), GroupId = group.Id, UserId = userId, DisplayName = user.DisplayName,
            Role = MemberRole.Owner, Position = 0, JoinedAt = now,
        };
        group.Members.Add(owner);
        foreach (var (name, index) in (request.Members ?? []).Select((n, i) => (n.Trim(), i)).Where(x => x.Item1.Length > 0))
        {
            group.Members.Add(new GroupMember
            {
                Id = Guid.CreateVersion7(), GroupId = group.Id, DisplayName = name, Role = MemberRole.Member,
                Position = index + 1, JoinedAt = now,
            });
        }

        db.Groups.Add(group);
        ActivityLog.Record(db, group.Id, owner, ActivityKinds.GroupCreated, new { name = group.Name, currency = group.CurrencyCode }, now);
        await db.SaveChangesAsync(ct);

        ETags.Set(context, group.Version);
        return TypedResults.CreatedAtRoute(ToDto(group, owner), "GetGroup", new { groupId = group.Id });
    }

    private static async Task<Ok<GroupDto>> GetGroup(CurrentGroup current, HttpContext context, QismaDbContext db, CancellationToken ct)
    {
        await db.Entry(current.Group).Collection(g => g.Members).LoadAsync(ct);
        ETags.Set(context, current.Group.Version);
        return TypedResults.Ok(ToDto(current.Group, current.Member));
    }

    private static async Task<IResult> UpdateGroup(
        UpdateGroupRequest request, CurrentGroup current, HttpContext context, QismaDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (!ETags.TryReadIfMatch(context.Request, out var version))
        {
            return ETags.PreconditionRequired();
        }

        var group = current.Group;
        db.Entry(group).Property(g => g.Version).OriginalValue = version;
        var currency = request.CurrencyCode.ToUpperInvariant();
        if (currency != group.CurrencyCode
            && (await db.Expenses.AnyAsync(e => e.GroupId == group.Id, ct) || await db.Settlements.AnyAsync(s => s.GroupId == group.Id, ct)))
        {
            return Problems.Conflict("The currency can't change now",
                "This group already has expenses or payments in its currency.", "group.currency_locked");
        }

        group.Name = request.Name.Trim();
        group.CurrencyCode = currency;
        ActivityLog.Record(db, group.Id, current.Member, ActivityKinds.GroupUpdated, new { name = group.Name, currency }, clock.GetUtcNow());
        await db.SaveChangesAsync(ct);

        await db.Entry(group).Collection(g => g.Members).LoadAsync(ct);
        ETags.Set(context, group.Version);
        return TypedResults.Ok(ToDto(group, current.Member));
    }

    private static async Task<IResult> SetArchived(
        CurrentGroup current, QismaDbContext db, TimeProvider clock, HttpContext context, bool archived, CancellationToken ct)
    {
        current.Group.ArchivedAt = archived ? current.Group.ArchivedAt ?? clock.GetUtcNow() : null;
        await db.SaveChangesAsync(ct);
        await db.Entry(current.Group).Collection(g => g.Members).LoadAsync(ct);
        ETags.Set(context, current.Group.Version);
        return TypedResults.Ok(ToDto(current.Group, current.Member));
    }

    private static async Task<Created<MemberDto>> AddMember(
        AddMemberRequest request, CurrentGroup current, QismaDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var position = await db.Members.Where(m => m.GroupId == current.Group.Id).MaxAsync(m => m.Position, ct) + 1;
        var member = new GroupMember
        {
            Id = Guid.CreateVersion7(), GroupId = current.Group.Id, DisplayName = request.DisplayName.Trim(),
            Role = MemberRole.Member, Position = position, JoinedAt = now,
        };
        db.Members.Add(member);
        ActivityLog.Record(db, current.Group.Id, current.Member, ActivityKinds.MemberAdded, new { member = member.DisplayName }, now);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/groups/{current.Group.Id}", ToDto(member, current.Member.Id));
    }

    private static async Task<IResult> RemoveMember(
        Guid memberId, CurrentGroup current, QismaDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var member = await db.Members.FirstOrDefaultAsync(m => m.Id == memberId && m.GroupId == current.Group.Id && m.RemovedAt == null, ct);
        if (member is null)
        {
            return Problems.NotFound("Member");
        }

        if (member.Role == MemberRole.Owner)
        {
            return Problems.Conflict("The owner can't be removed", "Archive the group instead.", "member.owner");
        }

        var balance = (await Ledger.BalancesAsync(db, current.Group.Id, ct)).First(b => b.MemberId == memberId);
        if (balance.Net != 0)
        {
            return Problems.Conflict("Settle up first",
                $"{member.DisplayName} still has a balance of {new Money(balance.Net, current.Currency)}.", "member.unsettled");
        }

        var now = clock.GetUtcNow();
        member.RemovedAt = now;
        ActivityLog.Record(db, current.Group.Id, current.Member, ActivityKinds.MemberRemoved, new { member = member.DisplayName }, now);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    internal static GroupDto ToDto(Group group, GroupMember me) => new(
        group.Id, group.Name, group.CurrencyCode, group.ArchivedAt is not null, me.Id, me.Role,
        group.Members.OrderBy(m => m.Position).Select(m => ToDto(m, me.Id)).ToList());

    private static MemberDto ToDto(GroupMember member, Guid myId) =>
        new(member.Id, member.DisplayName, member.Role, member.IsPlaceholder, member.Id == myId, member.RemovedAt is not null);
}
