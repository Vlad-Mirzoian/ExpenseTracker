using System.Linq.Expressions;
using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Services.Categorization;
using ExpenseTracker.Web.Services.Groups;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Web.Services.Transactions;

/// <param name="Id">The category or the group.</param>
public sealed record TotalItem(Guid Id, string Name, decimal Total, double Percentage);

public sealed record LabeledAmount(string Label, decimal Amount);

/// <param name="ExpensesByCategory">Categories add up to the total; groups may overlap.</param>
public sealed record Overview(
    DateTimeOffset From,
    decimal TotalExpenses,
    decimal TotalIncome,
    IReadOnlyList<TotalItem> ExpensesByCategory,
    IReadOnlyList<TotalItem> IncomeByCategory,
    IReadOnlyList<TotalItem> ExpensesByGroup,
    IReadOnlyList<TotalItem> IncomeByGroup);

public sealed record TransactionItem(
    Guid Id,
    string Description,
    decimal Amount,
    DateTimeOffset Date,
    Guid CategoryId,
    bool IsManuallyCategorized,
    Guid? CategoryRuleId,
    string SearchText);

/// <param name="ExpensesByMerchant">Grouped by the normalized description, so «АТБ» and «атб» are one slice.</param>
public sealed record TransactionPage(
    DateTimeOffset From,
    IReadOnlyList<TransactionItem> Items,
    int PageNumber,
    int PageSize,
    int TotalCount,
    IReadOnlyList<LabeledAmount> ExpensesByMerchant,
    IReadOnlyList<LabeledAmount> IncomeByMerchant)
{
    public int PageCount => Math.Max(1, (TotalCount + PageSize - 1) / PageSize);

    public bool HasPrevious => PageNumber > 1;

    public bool HasNext => PageNumber < PageCount;
}

/// <summary>
/// Reads and recategorizes the user's transactions. Only accounts counted in the statistics are
/// read (see BankAccount.IncludeInStats), without the transfers between them. Totals are computed
/// by the database.
/// </summary>
public sealed class TransactionService(AppDbContext db, CategorizationService categorization, TimeProvider time)
{
    public const int PeriodMonths = 12;

    /// <summary>
    /// Pie charts by description show at most this many slices; the rest is summed up.
    /// </summary>
    public const int ChartSlices = 10;

    public const string NotFoundMessage = "Транзакцію не знайдено.";

    public async Task<Overview> GetOverviewAsync(
        Guid userId, IReadOnlyList<GroupItem> groups, CancellationToken cancellationToken = default)
    {
        var from = PeriodStart();
        var counted = Counted(userId).Where(t => t.Date >= from);
        var totals = await counted
            .GroupBy(t => new { t.CategoryId, IsExpense = t.Amount < 0 })
            .Select(g => new { g.Key.CategoryId, g.Key.IsExpense, Total = g.Sum(t => t.Amount) })
            .ToListAsync(cancellationToken);
        var totalExpenses = -totals.Where(x => x.IsExpense).Sum(x => x.Total);
        var totalIncome = totals.Where(x => !x.IsExpense).Sum(x => x.Total);

        List<TotalItem> ByCategory(bool expenses, decimal grandTotal) => totals
            .Where(x => x.IsExpense == expenses && x.Total != 0)
            .Select(x => Item(x.CategoryId, BuiltInCategories.Find(x.CategoryId)?.Name ?? "?", Math.Abs(x.Total), grandTotal))
            .OrderByDescending(x => x.Total)
            .ToList();

        // A group may take operations of several categories and keywords: one query per group.
        var groupExpenses = new List<TotalItem>();
        var groupIncome = new List<TotalItem>();
        foreach (var group in groups)
        {
            var groupTotals = await counted
                .Where(group.Filter())
                .GroupBy(t => t.Amount < 0)
                .Select(g => new { IsExpense = g.Key, Total = g.Sum(t => t.Amount) })
                .ToListAsync(cancellationToken);
            foreach (var x in groupTotals.Where(x => x.Total != 0))
            {
                (x.IsExpense ? groupExpenses : groupIncome)
                    .Add(Item(group.Id, group.Name, Math.Abs(x.Total), x.IsExpense ? totalExpenses : totalIncome));
            }
        }

        return new Overview(
            from,
            totalExpenses,
            totalIncome,
            ByCategory(true, totalExpenses),
            ByCategory(false, totalIncome),
            [.. groupExpenses.OrderByDescending(x => x.Total)],
            [.. groupIncome.OrderByDescending(x => x.Total)]);
    }

    /// <summary>A page of the operations that match <paramref name="filter"/>, newest first, with charts.</summary>
    public async Task<TransactionPage> GetPageAsync(
        Guid userId, Expression<Func<Transaction, bool>> filter, int pageNumber, int pageSize,
        CancellationToken cancellationToken = default)
    {
        var from = PeriodStart();
        var query = Counted(userId).Where(t => t.Date >= from).Where(filter);

        var totalCount = await query.CountAsync(cancellationToken);
        var pageCount = Math.Max(1, (totalCount + pageSize - 1) / pageSize);
        pageNumber = Math.Clamp(pageNumber, 1, pageCount);

        var items = await query
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new TransactionItem(
                t.Id, t.Description, t.Amount, t.Date, t.CategoryId, t.IsManuallyCategorized, t.CategoryRuleId, t.SearchText))
            .ToListAsync(cancellationToken);

        var byMerchant = await query
            .GroupBy(t => new { t.MerchantKey, IsExpense = t.Amount < 0 })
            .Select(g => new { Label = g.Max(t => t.Description)!, g.Key.IsExpense, Total = g.Sum(t => t.Amount) })
            .ToListAsync(cancellationToken);

        return new TransactionPage(
            from,
            items,
            pageNumber,
            pageSize,
            totalCount,
            TopSlices(byMerchant.Where(x => x.IsExpense).Select(x => new LabeledAmount(x.Label, -x.Total))),
            TopSlices(byMerchant.Where(x => !x.IsExpense).Select(x => new LabeledAmount(x.Label, x.Total))));
    }

    /// <summary>
    /// Moves a transaction to another category and marks it as categorized by hand: rules no longer change it.
    /// </summary>
    public async Task<OperationResult> ChangeCategoryAsync(
        Guid userId, Guid transactionId, Guid categoryId, CancellationToken cancellationToken = default)
    {
        if (BuiltInCategories.Find(categoryId) is null)
        {
            return OperationResult.Invalid("Вибрано недійсну категорію.");
        }

        var updated = await db.Transactions
            .Where(t => t.Id == transactionId && t.UserId == userId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.CategoryId, categoryId)
                    .SetProperty(t => t.IsManuallyCategorized, true)
                    .SetProperty(t => t.CategoryRuleId, (Guid?)null),
                cancellationToken);
        return updated == 0 ? OperationResult.NotFound(NotFoundMessage) : OperationResult.Ok;
    }

    /// <summary>Gives a transaction categorized by hand back to the rules and the MCC code.</summary>
    public async Task<OperationResult> ResetCategoryAsync(Guid userId, Guid transactionId, CancellationToken cancellationToken = default)
    {
        var transaction = await db.Transactions.FirstOrDefaultAsync(t => t.Id == transactionId && t.UserId == userId, cancellationToken);
        if (transaction is null)
        {
            return OperationResult.NotFound(NotFoundMessage);
        }

        var (categorizer, revision) = await categorization.LoadAsync(userId, cancellationToken);
        var result = categorizer.Categorize(transaction.MerchantKey, transaction.SearchText, transaction.MccCode, transaction.Amount);
        transaction.IsManuallyCategorized = false;
        transaction.CategoryId = result.CategoryId;
        transaction.CategoryRuleId = result.RuleId;
        await db.SaveChangesAsync(cancellationToken);
        // A rule change running meanwhile skipped this operation while it was still manual.
        await categorization.RecategorizeIfRulesChangedAsync(userId, revision, cancellationToken);
        return OperationResult.Ok;
    }

    /// <summary>
    /// The transactions of the counted accounts. A transfer to or from another counted account
    /// (recognized by the IBAN of the other side) is neither spent nor earned, so it is left out;
    /// a transfer to an account that is not counted, e.g. a jar, stays an expense.
    /// </summary>
    private IQueryable<Transaction> Counted(Guid userId) =>
        db.Transactions.Where(t => t.UserId == userId
                                   && t.Account.IncludeInStats
                                   && !db.BankAccounts.Any(a => a.UserId == userId
                                                                && a.IncludeInStats
                                                                && a.Iban != null
                                                                && a.Iban == t.CounterIban));

    private DateTimeOffset PeriodStart() => time.GetUtcNow().AddMonths(-PeriodMonths);

    private static TotalItem Item(Guid id, string name, decimal total, decimal grandTotal) =>
        new(id, name, total, grandTotal == 0 ? 0 : (double)(total / grandTotal * 100));

    private static List<LabeledAmount> TopSlices(IEnumerable<LabeledAmount> amounts)
    {
        var sorted = amounts
            .Where(a => a.Amount != 0)
            .Select(a => a with { Label = string.IsNullOrWhiteSpace(a.Label) ? "Без опису" : a.Label })
            .OrderByDescending(a => a.Amount)
            .ToList();
        if (sorted.Count <= ChartSlices)
        {
            return sorted;
        }

        var top = sorted.Take(ChartSlices - 1).ToList();
        top.Add(new LabeledAmount("Решта", sorted.Skip(ChartSlices - 1).Sum(a => a.Amount)));
        return top;
    }
}
