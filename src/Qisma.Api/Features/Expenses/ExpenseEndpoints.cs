using System.Diagnostics.Metrics;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Qisma.Api.Common;
using Qisma.Api.Domain;
using Qisma.Api.Features.Rates;
using Qisma.Api.Infrastructure;

namespace Qisma.Api.Features.Expenses;

public sealed record SplitPartRequest(Guid MemberId, decimal Value);

public sealed record SaveExpenseRequest(
    string Description,
    string? Category,
    DateOnly Date,
    Guid PaidByMemberId,
    decimal Amount,
    string Currency,
    decimal? Rate,
    SplitType SplitType,
    IReadOnlyList<SplitPartRequest> Split);

public sealed record ShareDto(Guid MemberId, decimal Value, long AmountMinor);

public sealed record ExpenseDto(
    Guid Id,
    string Description,
    string Category,
    DateOnly Date,
    Guid PaidByMemberId,
    long AmountMinor,
    long OriginalMinor,
    string OriginalCurrency,
    decimal Rate,
    SplitType SplitType,
    IReadOnlyList<ShareDto> Shares,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    bool Deleted,
    string ETag);

public sealed record ExpensePage(IReadOnlyList<ExpenseDto> Items, int Total);

public sealed class SaveExpenseValidator : AbstractValidator<SaveExpenseRequest>
{
    public SaveExpenseValidator()
    {
        RuleFor(r => r.Description).NotEmpty().MaximumLength(120);
        RuleFor(r => r.Category).Must(c => c is null || ExpenseCategories.All.Contains(c)).WithMessage("Pick a category from the list.");
        RuleFor(r => r.Date).NotEmpty();
        RuleFor(r => r.Amount).GreaterThan(0).LessThan(1_000_000_000);
        RuleFor(r => r.Currency).Must(Currency.IsSupported).WithMessage("Pick a supported currency.");
        RuleFor(r => r.Rate).GreaterThan(0).LessThan(100_000).When(r => r.Rate is not null);
        RuleFor(r => r.SplitType).IsInEnum();
        RuleFor(r => r.Split).NotEmpty().WithMessage("Choose at least one person to split with.");
        RuleFor(r => r.Split).Must(s => s is null || s.Count <= 50);
    }
}

public sealed class ExpenseMetrics
{
    public const string MeterName = "Qisma";
    private readonly Counter<long> created;

    public ExpenseMetrics(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        created = meter.CreateCounter<long>("qisma.expenses.created", "{expense}", "Expenses added to groups");
    }

    public void Created(string splitType, bool foreignCurrency) =>
        created.Add(1, new("split_type", splitType), new("foreign_currency", foreignCurrency));
}

public static class ExpenseEndpoints
{
    public static void MapExpenses(this IEndpointRouteBuilder app)
    {
        var expenses = app.MapGroup("/api/groups/{groupId:guid}/expenses")
            .WithTags("Expenses").RequireAuthorization().RequireGroupMember();

        expenses.MapGet("/", ListExpenses);
        expenses.MapGet("/{expenseId:guid}", GetExpense).WithName("GetExpense");
        expenses.MapPost("/", AddExpense).RejectWhenArchived().Validate<SaveExpenseRequest>().Idempotent();
        expenses.MapPut("/{expenseId:guid}", EditExpense).RejectWhenArchived().Validate<SaveExpenseRequest>();
        expenses.MapDelete("/{expenseId:guid}", DeleteExpense).RejectWhenArchived();
        expenses.MapPost("/{expenseId:guid}/restore", RestoreExpense).RejectWhenArchived();
    }

    private static async Task<Ok<ExpensePage>> ListExpenses(
        CurrentGroup current, QismaDbContext db, CancellationToken ct, int page = 1, int pageSize = 50, bool includeDeleted = false)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var query = db.Expenses.AsNoTracking().Where(e => e.GroupId == current.Group.Id && (includeDeleted || e.DeletedAt == null));
        var total = await query.CountAsync(ct);
        var items = await query
            .Include(e => e.Shares)
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);
        return TypedResults.Ok(new ExpensePage(items.Select(ToDto).ToList(), total));
    }

    private static async Task<IResult> GetExpense(Guid expenseId, CurrentGroup current, HttpContext context, QismaDbContext db, CancellationToken ct)
    {
        var expense = await db.Expenses.AsNoTracking().Include(e => e.Shares)
            .FirstOrDefaultAsync(e => e.Id == expenseId && e.GroupId == current.Group.Id, ct);
        if (expense is null)
        {
            return Problems.NotFound("Expense");
        }

        ETags.Set(context, expense.Version);
        return TypedResults.Ok(ToDto(expense));
    }

    private static async Task<IResult> AddExpense(
        SaveExpenseRequest request, CurrentGroup current, HttpContext context, QismaDbContext db,
        ExchangeRateService rates, TimeProvider clock, ExpenseMetrics metrics, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var expense = new Expense
        {
            Id = Guid.CreateVersion7(),
            GroupId = current.Group.Id,
            CreatedByUserId = context.User.UserId(),
            CreatedAt = now,
        };

        var error = await Apply(request, expense, current, db, rates, ct);
        if (error is not null)
        {
            return error;
        }

        expense.UpdatedAt = now;
        db.Expenses.Add(expense);
        ActivityLog.Record(db, current.Group.Id, current.Member, ActivityKinds.ExpenseAdded, Summary(expense), now);
        await db.SaveChangesAsync(ct);
        metrics.Created(expense.SplitType.ToString(), expense.OriginalCurrency != current.Group.CurrencyCode);

        ETags.Set(context, expense.Version);
        return TypedResults.CreatedAtRoute(ToDto(expense), "GetExpense", new { groupId = current.Group.Id, expenseId = expense.Id });
    }

    private static async Task<IResult> EditExpense(
        Guid expenseId, SaveExpenseRequest request, CurrentGroup current, HttpContext context, QismaDbContext db,
        ExchangeRateService rates, TimeProvider clock, CancellationToken ct)
    {
        if (!ETags.TryReadIfMatch(context.Request, out var version))
        {
            return ETags.PreconditionRequired();
        }

        var expense = await db.Expenses.Include(e => e.Shares)
            .FirstOrDefaultAsync(e => e.Id == expenseId && e.GroupId == current.Group.Id && e.DeletedAt == null, ct);
        if (expense is null)
        {
            return Problems.NotFound("Expense");
        }

        if (!CanChange(expense.CreatedByUserId, current))
        {
            return OnlyCreatorOrOwner();
        }

        if (expense.Version != version)
        {
            return Stale(expense, context);
        }

        // Also checked by Postgres on save, in case someone else saves between this read and the update.
        db.Entry(expense).Property(e => e.Version).OriginalValue = version;
        var error = await Apply(request, expense, current, db, rates, ct);
        if (error is not null)
        {
            return error;
        }

        var now = clock.GetUtcNow();
        expense.UpdatedAt = now;
        ActivityLog.Record(db, current.Group.Id, current.Member, ActivityKinds.ExpenseEdited, Summary(expense), now);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            var latest = await db.Expenses.AsNoTracking().Include(e => e.Shares).FirstAsync(e => e.Id == expenseId, ct);
            return Stale(latest, context);
        }

        ETags.Set(context, expense.Version);
        return TypedResults.Ok(ToDto(expense));
    }

    private static async Task<IResult> DeleteExpense(
        Guid expenseId, CurrentGroup current, HttpContext context, QismaDbContext db, TimeProvider clock, CancellationToken ct) =>
        await SetDeleted(expenseId, deleted: true, current, context, db, clock, ct);

    private static async Task<IResult> RestoreExpense(
        Guid expenseId, CurrentGroup current, HttpContext context, QismaDbContext db, TimeProvider clock, CancellationToken ct) =>
        await SetDeleted(expenseId, deleted: false, current, context, db, clock, ct);

    /// <summary>Deleting is soft, so Undo is a restore, and balances and history stay explainable.</summary>
    private static async Task<IResult> SetDeleted(
        Guid expenseId, bool deleted, CurrentGroup current, HttpContext context, QismaDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var expense = await db.Expenses.Include(e => e.Shares).FirstOrDefaultAsync(e => e.Id == expenseId && e.GroupId == current.Group.Id, ct);
        if (expense is null)
        {
            return Problems.NotFound("Expense");
        }

        if (!CanChange(expense.CreatedByUserId, current))
        {
            return OnlyCreatorOrOwner();
        }

        if ((expense.DeletedAt is not null) == deleted)
        {
            return deleted ? TypedResults.NoContent() : TypedResults.Ok(ToDto(expense));
        }

        if (!deleted && await PaidByOrSharesRemovedMember(db, expense, ct))
        {
            return Problems.Conflict("This expense can't come back", "Someone in it has left the group.", "expense.member_removed");
        }

        var now = clock.GetUtcNow();
        expense.DeletedAt = deleted ? now : null;
        ActivityLog.Record(db, current.Group.Id, current.Member,
            deleted ? ActivityKinds.ExpenseDeleted : ActivityKinds.ExpenseRestored, Summary(expense), now);
        await db.SaveChangesAsync(ct);

        if (deleted)
        {
            return TypedResults.NoContent();
        }

        ETags.Set(context, expense.Version);
        return TypedResults.Ok(ToDto(expense));
    }

    /// <summary>Validates the request against the group and fills in the expense, converting and splitting the amount.</summary>
    private static async Task<IResult?> Apply(
        SaveExpenseRequest request, Expense expense, CurrentGroup current, QismaDbContext db, ExchangeRateService rates, CancellationToken ct)
    {
        var activeMembers = await db.Members
            .Where(m => m.GroupId == current.Group.Id && m.RemovedAt == null)
            .OrderBy(m => m.Position)
            .Select(m => m.Id)
            .ToListAsync(ct);
        if (!activeMembers.Contains(request.PaidByMemberId))
        {
            return Problems.Unprocessable("expense.payer", "Whoever paid has to be in the group.");
        }

        if (request.Split.Any(p => !activeMembers.Contains(p.MemberId)))
        {
            return Problems.Unprocessable("split.member", "Everyone in the split has to be in the group.");
        }

        var groupCurrency = current.Currency;
        var currency = Currency.Of(request.Currency);
        Money original;
        try
        {
            original = Money.FromMajor(request.Amount, currency);
        }
        catch (ArgumentException ex)
        {
            return Problems.Unprocessable("expense.decimals", ex.Message);
        }

        var rate = 1m;
        if (currency != groupCurrency)
        {
            if (request.Rate is { } given)
            {
                rate = decimal.Round(given, 8);
            }
            else if (await rates.GetRateAsync(currency.Code, groupCurrency.Code, ct) is { } quote)
            {
                rate = quote.Rate;
            }
            else
            {
                return Problems.Unprocessable("rate.unavailable",
                    $"There's no {currency.Code} to {groupCurrency.Code} rate right now. Enter the rate you used.");
            }
        }

        var converted = original.ConvertTo(groupCurrency, rate);
        if (converted.Minor <= 0)
        {
            return Problems.Unprocessable("expense.amount", "The amount is too small to record in this group's currency.");
        }

        // Keep the split in member order so leftover piastres always go to the same people.
        var parts = request.Split
            .OrderBy(p => activeMembers.IndexOf(p.MemberId))
            .Select(p => new SplitPart(p.MemberId, p.Value))
            .ToList();
        var shares = SplitAllocator.Split(request.SplitType, original, converted, parts);

        expense.Description = request.Description.Trim();
        expense.Category = request.Category ?? ExpenseCategories.Other;
        expense.Date = request.Date;
        expense.PaidByMemberId = request.PaidByMemberId;
        expense.OriginalMinor = original.Minor;
        expense.OriginalCurrency = currency.Code;
        expense.Rate = rate;
        expense.AmountMinor = converted.Minor;
        expense.SplitType = request.SplitType;

        // Update shares in place: removing and re-adding a row with the same key in one unit of work confuses the tracker.
        var byMember = shares.ToDictionary(s => s.MemberId);
        foreach (var gone in expense.Shares.Where(s => !byMember.ContainsKey(s.MemberId)).ToList())
        {
            expense.Shares.Remove(gone);
            db.ExpenseShares.Remove(gone);
        }

        foreach (var share in shares)
        {
            var value = request.SplitType == SplitType.Equal ? 1 : parts.First(p => p.MemberId == share.MemberId).Value;
            var row = expense.Shares.FirstOrDefault(s => s.MemberId == share.MemberId);
            if (row is null)
            {
                expense.Shares.Add(new ExpenseShare { ExpenseId = expense.Id, MemberId = share.MemberId, Value = value, AmountMinor = share.Minor });
            }
            else
            {
                row.Value = value;
                row.AmountMinor = share.Minor;
            }
        }

        // Shares come back in member order.
        expense.Shares = expense.Shares.OrderBy(s => activeMembers.IndexOf(s.MemberId)).ToList();
        return null;
    }

    private static async Task<bool> PaidByOrSharesRemovedMember(QismaDbContext db, Expense expense, CancellationToken ct)
    {
        var ids = expense.Shares.Select(s => s.MemberId).Append(expense.PaidByMemberId).ToList();
        return await db.Members.AnyAsync(m => ids.Contains(m.Id) && m.RemovedAt != null, ct);
    }

    private static bool CanChange(Guid createdBy, CurrentGroup current) =>
        current.Member.Role == MemberRole.Owner || current.Member.UserId == createdBy;

    private static ProblemHttpResult OnlyCreatorOrOwner() =>
        TypedResults.Problem(statusCode: StatusCodes.Status403Forbidden, title: "Only whoever added this, or the group owner, can change it");

    /// <summary>412 with the latest copy, so the app can show "someone changed this, here's the latest".</summary>
    private static IResult Stale(Expense latest, HttpContext context)
    {
        ETags.Set(context, latest.Version);
        return TypedResults.Problem(
            statusCode: StatusCodes.Status412PreconditionFailed,
            title: "Someone else changed this expense",
            detail: "It was changed after you opened it. Here's the latest version.",
            extensions: new Dictionary<string, object?> { ["code"] = "concurrency", ["latest"] = ToDto(latest) });
    }

    private static object Summary(Expense expense) => new
    {
        expenseId = expense.Id,
        description = expense.Description,
        amountMinor = expense.AmountMinor,
        originalMinor = expense.OriginalMinor,
        originalCurrency = expense.OriginalCurrency,
    };

    internal static ExpenseDto ToDto(Expense e) => new(
        e.Id, e.Description, e.Category, e.Date, e.PaidByMemberId, e.AmountMinor, e.OriginalMinor, e.OriginalCurrency, e.Rate,
        e.SplitType, e.Shares.Select(s => new ShareDto(s.MemberId, s.Value, s.AmountMinor)).ToList(),
        e.CreatedByUserId, e.CreatedAt, e.UpdatedAt, e.DeletedAt is not null, ETags.For(e.Version));
}
