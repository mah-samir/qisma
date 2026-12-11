using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Qisma.Api.Domain;

namespace Qisma.Api.Infrastructure;

public sealed class QismaDbContext(DbContextOptions<QismaDbContext> options)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
    /// <summary>Data Protection keys live in the database, so sign-in cookies and invite links survive a redeploy.</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Group> Groups => Set<Group>();

    public DbSet<GroupMember> Members => Set<GroupMember>();

    public DbSet<Expense> Expenses => Set<Expense>();

    public DbSet<ExpenseShare> ExpenseShares => Set<ExpenseShare>();

    public DbSet<Settlement> Settlements => Set<Settlement>();

    public DbSet<ActivityEntry> Activity => Set<ActivityEntry>();

    public DbSet<GroupInvite> Invites => Set<GroupInvite>();

    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();

    public DbSet<ExchangeRateSnapshot> ExchangeRates => Set<ExchangeRateSnapshot>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(user =>
        {
            user.Property(u => u.DisplayName).HasMaxLength(60);
            user.HasIndex(u => new { u.IsDemo, u.CreatedAt });
        });

        builder.Entity<Group>(group =>
        {
            group.Property(g => g.Id).ValueGeneratedNever();
            group.Property(g => g.Name).HasMaxLength(80);
            group.Property(g => g.CurrencyCode).HasMaxLength(3).IsFixedLength();
            // Npgsql maps a uint marked as a row version to the xmin system column.
            group.Property(g => g.Version).IsRowVersion();
            group.HasMany(g => g.Members).WithOne().HasForeignKey(m => m.GroupId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<GroupMember>(member =>
        {
            member.Property(m => m.Id).ValueGeneratedNever();
            member.Property(m => m.DisplayName).HasMaxLength(60);
            member.Property(m => m.Role).HasConversion<string>().HasMaxLength(10);
            member.HasOne(m => m.User).WithMany().HasForeignKey(m => m.UserId).OnDelete(DeleteBehavior.SetNull);
            // A user is in a group at most once.
            member.HasIndex(m => new { m.GroupId, m.UserId }).IsUnique().HasFilter("user_id IS NOT NULL");
            member.HasIndex(m => m.UserId);
        });

        // Links to members use NO ACTION rather than RESTRICT: Postgres checks NO ACTION at the end of the statement,
        // so deleting a whole group (members, expenses and payments together by cascade) works, while deleting a
        // single member who still has expenses is refused.
        builder.Entity<Expense>(expense =>
        {
            expense.Property(e => e.Id).ValueGeneratedNever();
            expense.Property(e => e.Description).HasMaxLength(120);
            expense.Property(e => e.Category).HasMaxLength(20);
            expense.Property(e => e.OriginalCurrency).HasMaxLength(3).IsFixedLength();
            expense.Property(e => e.Rate).HasPrecision(18, 8);
            expense.Property(e => e.SplitType).HasConversion<string>().HasMaxLength(12);
            expense.Property(e => e.Version).IsRowVersion();
            expense.HasOne<Group>().WithMany().HasForeignKey(e => e.GroupId).OnDelete(DeleteBehavior.Cascade);
            expense.HasOne<GroupMember>().WithMany().HasForeignKey(e => e.PaidByMemberId).OnDelete(DeleteBehavior.NoAction);
            expense.HasMany(e => e.Shares).WithOne().HasForeignKey(s => s.ExpenseId).OnDelete(DeleteBehavior.Cascade);
            expense.HasIndex(e => new { e.GroupId, e.Date });
        });

        builder.Entity<ExpenseShare>(share =>
        {
            share.HasKey(s => new { s.ExpenseId, s.MemberId });
            share.Property(s => s.Value).HasPrecision(18, 4);
            share.HasOne<GroupMember>().WithMany().HasForeignKey(s => s.MemberId).OnDelete(DeleteBehavior.NoAction);
        });

        builder.Entity<Settlement>(settlement =>
        {
            settlement.Property(s => s.Id).ValueGeneratedNever();
            settlement.Property(s => s.Note).HasMaxLength(120);
            settlement.HasOne<Group>().WithMany().HasForeignKey(s => s.GroupId).OnDelete(DeleteBehavior.Cascade);
            settlement.HasOne<GroupMember>().WithMany().HasForeignKey(s => s.FromMemberId).OnDelete(DeleteBehavior.NoAction);
            settlement.HasOne<GroupMember>().WithMany().HasForeignKey(s => s.ToMemberId).OnDelete(DeleteBehavior.NoAction);
            settlement.HasIndex(s => s.GroupId);
        });

        builder.Entity<ActivityEntry>(entry =>
        {
            entry.Property(a => a.Kind).HasMaxLength(40);
            entry.Property(a => a.ActorName).HasMaxLength(60);
            entry.Property(a => a.Data).HasColumnType("jsonb");
            entry.HasOne<Group>().WithMany().HasForeignKey(a => a.GroupId).OnDelete(DeleteBehavior.Cascade);
            entry.HasIndex(a => new { a.GroupId, a.Id });
        });

        builder.Entity<GroupInvite>(invite =>
        {
            invite.Property(i => i.Id).ValueGeneratedNever();
            invite.HasOne<Group>().WithMany().HasForeignKey(i => i.GroupId).OnDelete(DeleteBehavior.Cascade);
            invite.HasOne<GroupMember>().WithMany().HasForeignKey(i => i.MemberId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<IdempotencyRecord>(record =>
        {
            record.HasKey(r => new { r.UserId, r.Key });
            record.Property(r => r.Key).HasMaxLength(100);
            record.Property(r => r.RequestHash).HasMaxLength(64);
            // Plain text, not jsonb: jsonb reorders keys, and a replay should match the first response byte for byte.
            record.Property(r => r.ResponseBody).HasColumnType("text");
            record.HasIndex(r => r.CreatedAt);
        });

        builder.Entity<ExchangeRateSnapshot>(rate =>
        {
            rate.HasKey(r => new { r.BaseCurrency, r.QuoteCurrency });
            rate.Property(r => r.BaseCurrency).HasMaxLength(3).IsFixedLength();
            rate.Property(r => r.QuoteCurrency).HasMaxLength(3).IsFixedLength();
            rate.Property(r => r.Rate).HasPrecision(18, 8);
        });
    }
}
