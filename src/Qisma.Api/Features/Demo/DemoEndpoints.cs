using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Qisma.Api.Common;
using Qisma.Api.Domain;
using Qisma.Api.Features.Auth;
using Qisma.Api.Infrastructure;

namespace Qisma.Api.Features.Demo;

public sealed class DemoOptions
{
    /// <summary>How long a sandbox lives before the cleanup service deletes it.</summary>
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(24);

    /// <summary>How often the cleanup service looks for expired sandboxes.</summary>
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromMinutes(30);
}

/// <summary>
/// "Try the demo": every visitor gets a private sandbox account with two seeded groups, signed in straight away.
/// Nobody sees anyone else's changes, and nothing needs resetting because <see cref="DemoCleanupService"/> deletes
/// sandboxes after a day.
/// </summary>
public static class DemoEndpoints
{
    public const string RateLimit = "demo";

    public static void MapDemo(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/demo", StartDemo).WithTags("Demo").AllowAnonymous().RequireRateLimiting(RateLimit);

    private static async Task<Ok<SessionResponse>> StartDemo(
        HttpContext context, QismaDbContext db, UserManager<AppUser> users, SignInManager<AppUser> signIn,
        TimeProvider clock, IOptions<GoogleAuthOptions> google, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var id = Guid.CreateVersion7();
        var user = new AppUser
        {
            Id = id,
            UserName = $"demo-{id:N}@demo.invalid",
            Email = $"demo-{id:N}@demo.invalid",
            DisplayName = "You",
            IsDemo = true,
            CreatedAt = now,
        };
        var created = await users.CreateAsync(user);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException("Could not create a demo user: " + string.Join(", ", created.Errors.Select(e => e.Description)));
        }

        DemoData.Seed(db, user, now);
        await db.SaveChangesAsync(ct);

        await AuthEndpoints.SignInAndRefreshToken(context, signIn, user);
        return TypedResults.Ok(new SessionResponse(AuthEndpoints.ToDto(user), google.Value.Enabled));
    }
}

/// <summary>Two believable groups: a trip with a dollar expense, and flatmates splitting rent by room size.</summary>
internal static class DemoData
{
    public static void Seed(QismaDbContext db, AppUser user, DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);

        var trip = NewGroup(db, "Dahab trip", "EGP", user, now, "Sara", "Omar", "Laila");
        var (you, sara, omar, laila) = (trip[0], trip[1], trip[2], trip[3]);
        AddExpense(db, you, "Hotel, two nights", "travel", today.AddDays(-12), you, 6000_00, SplitType.Equal, [(you, 1), (sara, 1), (omar, 1), (laila, 1)], now);
        AddExpense(db, you, "Diving trip", "entertainment", today.AddDays(-11), sara, 120_00, SplitType.Equal, [(you, 1), (sara, 1), (omar, 1)], now,
            currency: "USD", rate: 48.50m);
        AddExpense(db, you, "Seafood dinner", "food", today.AddDays(-11), omar, 1450_00, SplitType.Equal, [(you, 1), (sara, 1), (omar, 1), (laila, 1)], now);
        AddExpense(db, you, "Bus tickets", "transport", today.AddDays(-13), laila, 1100_00, SplitType.Exact,
            [(you, 275), (sara, 275), (omar, 275), (laila, 275)], now);
        db.Settlements.Add(new Settlement
        {
            Id = Guid.CreateVersion7(), GroupId = you.GroupId, FromMemberId = omar.Id, ToMemberId = you.Id, AmountMinor = 500_00,
            Date = today.AddDays(-9), Note = "Cash at the bus station", CreatedByUserId = user.Id, CreatedAt = now,
        });
        ActivityLog.Record(db, you.GroupId, you, ActivityKinds.SettlementRecorded, new { from = "Omar", to = "You", amountMinor = 500_00 }, now);

        var flat = NewGroup(db, "Flat 12, Zamalek", "EGP", user, now, "Karim", "Nour");
        var (me, karim, nour) = (flat[0], flat[1], flat[2]);
        AddExpense(db, me, "Rent (big room counts double)", "housing", today.AddDays(-20), me, 15000_00, SplitType.Shares, [(me, 2), (karim, 1), (nour, 1)], now);
        AddExpense(db, me, "Internet", "utilities", today.AddDays(-18), karim, 650_00, SplitType.Equal, [(me, 1), (karim, 1), (nour, 1)], now);
        AddExpense(db, me, "Electricity", "utilities", today.AddDays(-6), nour, 830_00, SplitType.Percentage, [(me, 40), (karim, 30), (nour, 30)], now);
        AddExpense(db, me, "Groceries", "groceries", today.AddDays(-3), me, 1240_50, SplitType.Equal, [(me, 1), (karim, 1), (nour, 1)], now);
    }

    private static List<GroupMember> NewGroup(QismaDbContext db, string name, string currency, AppUser owner, DateTimeOffset now, params string[] others)
    {
        var group = new Group { Id = Guid.CreateVersion7(), Name = name, CurrencyCode = currency, CreatedAt = now };
        group.Members.Add(new GroupMember
        {
            Id = Guid.CreateVersion7(), GroupId = group.Id, UserId = owner.Id, DisplayName = owner.DisplayName,
            Role = MemberRole.Owner, Position = 0, JoinedAt = now,
        });
        group.Members.AddRange(others.Select((n, i) => new GroupMember
        {
            Id = Guid.CreateVersion7(), GroupId = group.Id, DisplayName = n, Role = MemberRole.Member, Position = i + 1, JoinedAt = now,
        }));
        db.Groups.Add(group);
        ActivityLog.Record(db, group.Id, group.Members[0], ActivityKinds.GroupCreated, new { name, currency }, now);
        return group.Members;
    }

    private static void AddExpense(
        QismaDbContext db, GroupMember actor, string description, string category, DateOnly date, GroupMember paidBy, long minor,
        SplitType type, (GroupMember Member, decimal Value)[] split, DateTimeOffset now, string currency = "EGP", decimal rate = 1m)
    {
        var original = new Money(minor, Currency.Of(currency));
        var converted = original.ConvertTo(Currency.Of("EGP"), rate);
        var parts = split.Select(s => new SplitPart(s.Member.Id, s.Value)).ToList();
        var shares = SplitAllocator.Split(type, original, converted, parts);
        var expense = new Expense
        {
            Id = Guid.CreateVersion7(), GroupId = actor.GroupId, Description = description, Category = category, Date = date,
            PaidByMemberId = paidBy.Id, OriginalMinor = original.Minor, OriginalCurrency = currency, Rate = rate,
            AmountMinor = converted.Minor, SplitType = type, CreatedByUserId = actor.UserId!.Value, CreatedAt = now, UpdatedAt = now,
            Shares = shares.Select((s, i) => new ExpenseShare { MemberId = s.MemberId, Value = parts[i].Value, AmountMinor = s.Minor }).ToList(),
        };
        db.Expenses.Add(expense);
        ActivityLog.Record(db, actor.GroupId, actor, ActivityKinds.ExpenseAdded,
            new { expenseId = expense.Id, description, amountMinor = expense.AmountMinor, originalMinor = minor, originalCurrency = currency }, now);
    }
}

/// <summary>Deletes demo sandboxes older than their lifetime, on a <see cref="PeriodicTimer"/>.</summary>
public sealed class DemoCleanupService(
    IServiceScopeFactory scopes, TimeProvider clock, IOptions<DemoOptions> options, ILogger<DemoCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.CleanupInterval, clock);
        do
        {
            try
            {
                var deleted = await CleanUpAsync(stoppingToken);
                if (deleted > 0)
                {
                    logger.LogInformation("Deleted {Count} expired demo sandboxes", deleted);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Demo cleanup failed; trying again next round");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task<int> CleanUpAsync(CancellationToken cancellationToken)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<QismaDbContext>();
        var cutoff = clock.GetUtcNow() - options.Value.Lifetime;

        var expired = await db.Users.Where(u => u.IsDemo && u.CreatedAt < cutoff).OrderBy(u => u.CreatedAt).Select(u => u.Id).Take(500).ToListAsync(cancellationToken);
        if (expired.Count == 0)
        {
            return 0;
        }

        // Retries (EnableRetryOnFailure) must wrap the whole transaction, so it runs through the execution strategy.
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var groups = await db.Groups
                .Where(g => g.Members.Any(m => m.Role == MemberRole.Owner && m.UserId != null && expired.Contains(m.UserId.Value)))
                .Select(g => g.Id)
                .ToListAsync(ct);
            // Shares, expenses and payments point at members without cascading (so a member with history can't be
            // deleted by accident), so the sandbox's rows go child first rather than through one group cascade.
            await db.ExpenseShares.Where(s => db.Expenses.Any(e => e.Id == s.ExpenseId && groups.Contains(e.GroupId))).ExecuteDeleteAsync(ct);
            await db.Expenses.Where(e => groups.Contains(e.GroupId)).ExecuteDeleteAsync(ct);
            await db.Settlements.Where(s => groups.Contains(s.GroupId)).ExecuteDeleteAsync(ct);
            await db.Groups.Where(g => groups.Contains(g.Id)).ExecuteDeleteAsync(ct);
            await db.IdempotencyRecords.Where(r => expired.Contains(r.UserId)).ExecuteDeleteAsync(ct);
            await db.Users.Where(u => expired.Contains(u.Id)).ExecuteDeleteAsync(ct);
            await transaction.CommitAsync(ct);
        }, cancellationToken);
        return expired.Count;
    }
}
