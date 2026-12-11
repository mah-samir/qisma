using System.Text.Json;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Qisma.Api.Common;
using Qisma.Api.Domain;
using Qisma.Api.Infrastructure;

namespace Qisma.Api.Features.Balances;

public sealed record BalanceDto(Guid MemberId, string DisplayName, long PaidMinor, long ShareMinor, long NetMinor);

public sealed record TransferDto(Guid FromMemberId, Guid ToMemberId, long AmountMinor);

public sealed record BalancesResponse(string CurrencyCode, IReadOnlyList<BalanceDto> Members, IReadOnlyList<TransferDto> SettleUp, bool AllSettled);

public sealed record RecordSettlementRequest(Guid FromMemberId, Guid ToMemberId, decimal Amount, DateOnly Date, string? Note);

public sealed record SettlementDto(Guid Id, Guid FromMemberId, Guid ToMemberId, long AmountMinor, DateOnly Date, string? Note, Guid CreatedByUserId, DateTimeOffset CreatedAt);

public sealed record ActivityDto(long Id, string Kind, string ActorName, DateTimeOffset At, JsonElement Data);

public sealed record CategoryTotal(string Category, long AmountMinor);

public sealed record MonthTotal(string Month, long AmountMinor);

public sealed record MemberShareTotal(Guid MemberId, string DisplayName, long ShareMinor, long PaidMinor);

public sealed record DashboardResponse(
    string CurrencyCode, long TotalMinor, int ExpenseCount, IReadOnlyList<CategoryTotal> ByCategory,
    IReadOnlyList<MonthTotal> ByMonth, IReadOnlyList<MemberShareTotal> ByMember);

public sealed class RecordSettlementValidator : AbstractValidator<RecordSettlementRequest>
{
    public RecordSettlementValidator()
    {
        RuleFor(r => r.Amount).GreaterThan(0).LessThan(1_000_000_000);
        RuleFor(r => r.ToMemberId).NotEqual(r => r.FromMemberId).WithMessage("Someone can't pay themselves.");
        RuleFor(r => r.Date).NotEmpty();
        RuleFor(r => r.Note).MaximumLength(120);
    }
}

public static class BalanceEndpoints
{
    public static void MapBalances(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/groups/{groupId:guid}").RequireAuthorization().RequireGroupMember();

        group.MapGet("/balances", GetBalances).WithTags("Balances");
        group.MapGet("/settlements", ListSettlements).WithTags("Settlements");
        group.MapPost("/settlements", RecordSettlement).WithTags("Settlements")
            .RejectWhenArchived().Validate<RecordSettlementRequest>().Idempotent();
        group.MapDelete("/settlements/{settlementId:guid}", DeleteSettlement).WithTags("Settlements").RejectWhenArchived();
        group.MapGet("/activity", GetActivity).WithTags("Activity");
        group.MapGet("/dashboard", GetDashboard).WithTags("Dashboard");
    }

    private static async Task<Ok<BalancesResponse>> GetBalances(CurrentGroup current, QismaDbContext db, CancellationToken ct)
    {
        var names = await db.Members.AsNoTracking().Where(m => m.GroupId == current.Group.Id)
            .ToDictionaryAsync(m => m.Id, m => (m.DisplayName, Removed: m.RemovedAt != null), ct);
        var balances = await Ledger.BalancesAsync(db, current.Group.Id, ct);
        var plan = SettlementPlanner.Plan(balances.Select(b => (b.MemberId, b.Net)).ToList());

        var members = balances
            .Where(b => !names[b.MemberId].Removed || b.Net != 0)
            .Select(b => new BalanceDto(b.MemberId, names[b.MemberId].DisplayName, b.Paid, b.Share, b.Net))
            .ToList();
        return TypedResults.Ok(new BalancesResponse(
            current.Group.CurrencyCode, members, plan.Select(t => new TransferDto(t.From, t.To, t.Minor)).ToList(), plan.Count == 0));
    }

    private static async Task<Ok<List<SettlementDto>>> ListSettlements(CurrentGroup current, QismaDbContext db, CancellationToken ct) =>
        TypedResults.Ok(await db.Settlements.AsNoTracking()
            .Where(s => s.GroupId == current.Group.Id && s.DeletedAt == null)
            .OrderByDescending(s => s.Date).ThenByDescending(s => s.CreatedAt)
            .Select(s => new SettlementDto(s.Id, s.FromMemberId, s.ToMemberId, s.AmountMinor, s.Date, s.Note, s.CreatedByUserId, s.CreatedAt))
            .ToListAsync(ct));

    /// <summary>"Sara paid Omar 250 EGP": moves Sara's balance up and Omar's down by the same amount.</summary>
    private static async Task<IResult> RecordSettlement(
        RecordSettlementRequest request, CurrentGroup current, HttpContext context, QismaDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var members = await db.Members.AsNoTracking()
            .Where(m => m.GroupId == current.Group.Id && m.RemovedAt == null && (m.Id == request.FromMemberId || m.Id == request.ToMemberId))
            .ToDictionaryAsync(m => m.Id, m => m.DisplayName, ct);
        if (members.Count != 2)
        {
            return Problems.Unprocessable("settlement.member", "Both people have to be in the group.");
        }

        Money amount;
        try
        {
            amount = Money.FromMajor(request.Amount, current.Currency);
        }
        catch (ArgumentException ex)
        {
            return Problems.Unprocessable("settlement.decimals", ex.Message);
        }

        var now = clock.GetUtcNow();
        var settlement = new Settlement
        {
            Id = Guid.CreateVersion7(), GroupId = current.Group.Id, FromMemberId = request.FromMemberId, ToMemberId = request.ToMemberId,
            AmountMinor = amount.Minor, Date = request.Date, Note = request.Note?.Trim(), CreatedByUserId = context.User.UserId(), CreatedAt = now,
        };
        db.Settlements.Add(settlement);
        ActivityLog.Record(db, current.Group.Id, current.Member, ActivityKinds.SettlementRecorded, new
        {
            settlementId = settlement.Id,
            from = members[request.FromMemberId],
            to = members[request.ToMemberId],
            amountMinor = amount.Minor,
        }, now);
        await db.SaveChangesAsync(ct);

        return TypedResults.Created($"/api/groups/{current.Group.Id}/settlements",
            new SettlementDto(settlement.Id, settlement.FromMemberId, settlement.ToMemberId, settlement.AmountMinor, settlement.Date,
                settlement.Note, settlement.CreatedByUserId, settlement.CreatedAt));
    }

    private static async Task<IResult> DeleteSettlement(
        Guid settlementId, CurrentGroup current, QismaDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var settlement = await db.Settlements.FirstOrDefaultAsync(s => s.Id == settlementId && s.GroupId == current.Group.Id && s.DeletedAt == null, ct);
        if (settlement is null)
        {
            return Problems.NotFound("Payment");
        }

        if (current.Member.Role != MemberRole.Owner && current.Member.UserId != settlement.CreatedByUserId)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Only whoever recorded this, or the group owner, can delete it");
        }

        var now = clock.GetUtcNow();
        settlement.DeletedAt = now;
        var names = await db.Members.Where(m => m.Id == settlement.FromMemberId || m.Id == settlement.ToMemberId)
            .ToDictionaryAsync(m => m.Id, m => m.DisplayName, ct);
        ActivityLog.Record(db, current.Group.Id, current.Member, ActivityKinds.SettlementDeleted, new
        {
            settlementId,
            from = names[settlement.FromMemberId],
            to = names[settlement.ToMemberId],
            amountMinor = settlement.AmountMinor,
        }, now);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    /// <summary>Newest first, 30 at a time; pass the last id you have as <c>before</c> for the next page.</summary>
    private static async Task<Ok<List<ActivityDto>>> GetActivity(
        CurrentGroup current, QismaDbContext db, CancellationToken ct, long? before = null, int take = 30)
    {
        take = Math.Clamp(take, 1, 100);
        var entries = await db.Activity.AsNoTracking()
            .Where(a => a.GroupId == current.Group.Id && (before == null || a.Id < before))
            .OrderByDescending(a => a.Id)
            .Take(take)
            .ToListAsync(ct);
        return TypedResults.Ok(entries
            .Select(a => new ActivityDto(a.Id, a.Kind, a.ActorName, a.At, JsonDocument.Parse(a.Data).RootElement.Clone()))
            .ToList());
    }

    private static async Task<Ok<DashboardResponse>> GetDashboard(CurrentGroup current, QismaDbContext db, CancellationToken ct)
    {
        var expenses = db.Expenses.AsNoTracking().Where(e => e.GroupId == current.Group.Id && e.DeletedAt == null);

        var byCategory = await expenses.GroupBy(e => e.Category)
            .Select(g => new CategoryTotal(g.Key, g.Sum(e => e.AmountMinor)))
            .ToListAsync(ct);
        var byMonth = await expenses.GroupBy(e => new { e.Date.Year, e.Date.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(e => e.AmountMinor) })
            .ToListAsync(ct);
        var balances = await Ledger.BalancesAsync(db, current.Group.Id, ct);
        var names = await db.Members.AsNoTracking().Where(m => m.GroupId == current.Group.Id).ToDictionaryAsync(m => m.Id, m => m.DisplayName, ct);

        return TypedResults.Ok(new DashboardResponse(
            current.Group.CurrencyCode,
            byCategory.Sum(c => c.AmountMinor),
            await expenses.CountAsync(ct),
            byCategory.OrderByDescending(c => c.AmountMinor).ToList(),
            byMonth.OrderBy(m => m.Year).ThenBy(m => m.Month).Select(m => new MonthTotal($"{m.Year:D4}-{m.Month:D2}", m.Total)).ToList(),
            balances.Where(b => b.Share != 0 || b.Paid != 0)
                .Select(b => new MemberShareTotal(b.MemberId, names[b.MemberId], b.Share, b.Paid)).ToList()));
    }
}
