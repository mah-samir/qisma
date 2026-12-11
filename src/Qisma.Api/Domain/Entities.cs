using Microsoft.AspNetCore.Identity;

namespace Qisma.Api.Domain;

public sealed class AppUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>A "Try the demo" sandbox account; deleted with its groups after 24 hours.</summary>
    public bool IsDemo { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public enum MemberRole
{
    Member,
    Owner,
}

public sealed class Group
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    /// <summary>ISO 4217 code every balance in the group is kept in.</summary>
    public string CurrencyCode { get; set; } = "EGP";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ArchivedAt { get; set; }

    /// <summary>Postgres xmin, used as the ETag for optimistic concurrency.</summary>
    public uint Version { get; set; }

    public List<GroupMember> Members { get; set; } = [];
}

/// <summary>
/// A person in a group. <see cref="UserId"/> is null for a placeholder ("Omar, not signed up yet")
/// that a real person claims later through an invite link.
/// </summary>
public sealed class GroupMember
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }

    public Guid? UserId { get; set; }

    public AppUser? User { get; set; }

    public string DisplayName { get; set; } = string.Empty;

    public MemberRole Role { get; set; }

    /// <summary>Keeps the order people were added in, which breaks ties when splitting leftover piastres.</summary>
    public int Position { get; set; }

    public DateTimeOffset JoinedAt { get; set; }

    /// <summary>Removed members stay in the history of old expenses but can't be picked for new ones.</summary>
    public DateTimeOffset? RemovedAt { get; set; }

    public bool IsPlaceholder => UserId is null;
}

public sealed class Expense
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }

    public string Description { get; set; } = string.Empty;

    public string Category { get; set; } = ExpenseCategories.Other;

    public DateOnly Date { get; set; }

    public Guid PaidByMemberId { get; set; }

    /// <summary>The amount as entered, in <see cref="OriginalCurrency"/>.</summary>
    public long OriginalMinor { get; set; }

    public string OriginalCurrency { get; set; } = string.Empty;

    /// <summary>Units of the group currency per unit of the original currency (1 when they're the same).</summary>
    public decimal Rate { get; set; } = 1m;

    /// <summary>The amount in the group's currency; the shares always add up to it.</summary>
    public long AmountMinor { get; set; }

    public SplitType SplitType { get; set; }

    public Guid CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public uint Version { get; set; }

    public List<ExpenseShare> Shares { get; set; } = [];
}

public sealed class ExpenseShare
{
    public Guid ExpenseId { get; set; }

    public Guid MemberId { get; set; }

    /// <summary>The value the split was entered with (an amount, a percentage or a share count), kept for editing.</summary>
    public decimal Value { get; set; }

    public long AmountMinor { get; set; }
}

public sealed class Settlement
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }

    public Guid FromMemberId { get; set; }

    public Guid ToMemberId { get; set; }

    public long AmountMinor { get; set; }

    public DateOnly Date { get; set; }

    public string? Note { get; set; }

    public Guid CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }
}

/// <summary>One line of a group's history ("Sara added Dinner, 600 EGP"), with its details as jsonb.</summary>
public sealed class ActivityEntry
{
    public long Id { get; set; }

    public Guid GroupId { get; set; }

    public Guid? ActorUserId { get; set; }

    public string ActorName { get; set; } = string.Empty;

    public string Kind { get; set; } = string.Empty;

    public string Data { get; set; } = "{}";

    public DateTimeOffset At { get; set; }
}

public sealed class GroupInvite
{
    public Guid Id { get; set; }

    public Guid GroupId { get; set; }

    /// <summary>The placeholder this invite lets someone claim, or null to join as a new member.</summary>
    public Guid? MemberId { get; set; }

    public Guid CreatedByUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? UsedAt { get; set; }
}

/// <summary>The first response to a create request, replayed when the same Idempotency-Key comes again.</summary>
public sealed class IdempotencyRecord
{
    public Guid UserId { get; set; }

    public string Key { get; set; } = string.Empty;

    public string RequestHash { get; set; } = string.Empty;

    /// <summary>0 while the first request is still running.</summary>
    public int StatusCode { get; set; }

    public string? ResponseBody { get; set; }

    public string? Location { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class ExchangeRateSnapshot
{
    public string BaseCurrency { get; set; } = string.Empty;

    public string QuoteCurrency { get; set; } = string.Empty;

    public decimal Rate { get; set; }

    /// <summary>When the provider last updated the rate.</summary>
    public DateTimeOffset AsOf { get; set; }
}

public static class ExpenseCategories
{
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All =
        ["food", "groceries", "transport", "housing", "utilities", "entertainment", "travel", "shopping", "health", Other];
}

public static class ActivityKinds
{
    public const string GroupCreated = "group.created";
    public const string GroupUpdated = "group.updated";
    public const string MemberAdded = "member.added";
    public const string MemberJoined = "member.joined";
    public const string MemberRemoved = "member.removed";
    public const string ExpenseAdded = "expense.added";
    public const string ExpenseEdited = "expense.edited";
    public const string ExpenseDeleted = "expense.deleted";
    public const string ExpenseRestored = "expense.restored";
    public const string SettlementRecorded = "settlement.recorded";
    public const string SettlementDeleted = "settlement.deleted";
}
