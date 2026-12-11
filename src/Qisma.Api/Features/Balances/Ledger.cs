using Microsoft.EntityFrameworkCore;
using Qisma.Api.Domain;
using Qisma.Api.Infrastructure;

namespace Qisma.Api.Features.Balances;

/// <summary>Balances straight from the database: three grouped sums per request, whatever the number of expenses.</summary>
public static class Ledger
{
    public static async Task<Dictionary<Guid, IReadOnlyList<MemberBalance>>> BalancesAsync(
        QismaDbContext db, IReadOnlyCollection<Guid> groupIds, CancellationToken cancellationToken)
    {
        var members = await db.Members.AsNoTracking()
            .Where(m => groupIds.Contains(m.GroupId))
            .OrderBy(m => m.Position)
            .Select(m => new { m.GroupId, m.Id })
            .ToListAsync(cancellationToken);

        var paid = await db.Expenses.AsNoTracking()
            .Where(e => groupIds.Contains(e.GroupId) && e.DeletedAt == null)
            .GroupBy(e => e.PaidByMemberId)
            .Select(g => new { MemberId = g.Key, Total = g.Sum(e => e.AmountMinor) })
            .ToDictionaryAsync(x => x.MemberId, x => x.Total, cancellationToken);

        var shares = await db.ExpenseShares.AsNoTracking()
            .Where(s => db.Expenses.Any(e => e.Id == s.ExpenseId && groupIds.Contains(e.GroupId) && e.DeletedAt == null))
            .GroupBy(s => s.MemberId)
            .Select(g => new { MemberId = g.Key, Total = g.Sum(s => s.AmountMinor) })
            .ToDictionaryAsync(x => x.MemberId, x => x.Total, cancellationToken);

        var settlements = await db.Settlements.AsNoTracking()
            .Where(s => groupIds.Contains(s.GroupId) && s.DeletedAt == null)
            .GroupBy(s => new { s.GroupId, s.FromMemberId, s.ToMemberId })
            .Select(g => new { g.Key.GroupId, g.Key.FromMemberId, g.Key.ToMemberId, Total = g.Sum(s => s.AmountMinor) })
            .ToListAsync(cancellationToken);

        return members
            .GroupBy(m => m.GroupId)
            .ToDictionary(
                g => g.Key,
                g => BalanceCalculator.FromTotals(
                    g.Select(m => m.Id).ToList(),
                    paid,
                    shares,
                    settlements.Where(s => s.GroupId == g.Key)
                        .Select(s => new SettlementLedgerEntry(s.FromMemberId, s.ToMemberId, s.Total))));
    }

    public static async Task<IReadOnlyList<MemberBalance>> BalancesAsync(QismaDbContext db, Guid groupId, CancellationToken cancellationToken) =>
        (await BalancesAsync(db, [groupId], cancellationToken)).GetValueOrDefault(groupId) ?? [];
}
