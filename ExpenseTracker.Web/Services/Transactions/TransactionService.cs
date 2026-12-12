using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Services.Categories;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Web.Services.Transactions;

public sealed record CategoryTotal(Guid CategoryId, string Name, bool IsBuiltIn, decimal Total, double Percentage);

public sealed record LabeledAmount(string Label, decimal Amount);

/// <param name="Expenses">Built-in categories first (they add up to the total), then custom ones.</param>
public sealed record Overview(
    DateTimeOffset From,
    decimal TotalExpenses,
    decimal TotalIncome,
    IReadOnlyList<CategoryTotal> Expenses,
    IReadOnlyList<CategoryTotal> Income);

public sealed record TransactionItem(
    Guid Id, string Description, decimal Amount, DateTimeOffset Date, Guid CategoryId, bool IsManuallyCategorized);

public sealed record CategoryTransactions(
    CategoryItem Category,
    DateTimeOffset From,
    IReadOnlyList<TransactionItem> Items,
    int PageNumber,
    int PageSize,
    int TotalCount,
    IReadOnlyList<LabeledAmount> ExpensesByDescription,
    IReadOnlyList<LabeledAmount> IncomeByDescription)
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
public sealed class TransactionService(AppDbContext db, TimeProvider time)
{
    public const int PeriodMonths = 12;

    /// <summary>
    /// Pie charts by description show at most this many slices; the rest is summed up.
    /// </summary>
    public const int ChartSlices = 10;

    public async Task<Overview> GetOverviewAsync(
        Guid userId, IReadOnlyList<CategoryItem> categories, CancellationToken cancellationToken = default)
    {
        var from = PeriodStart();
        var totals = await Counted(userId)
            .Where(t => t.Date >= from)
            .GroupBy(t => new { t.CategoryId, IsExpense = t.Amount < 0 })
            .Select(g => new { g.Key.CategoryId, g.Key.IsExpense, Total = g.Sum(t => t.Amount) })
            .ToListAsync(cancellationToken);

        var totalExpenses = -totals.Where(x => x.IsExpense).Sum(x => x.Total);
        var totalIncome = totals.Where(x => !x.IsExpense).Sum(x => x.Total);

        List<CategoryTotal> ByCategory(bool expenses, decimal grandTotal)
        {
            var byBaseCategory = totals
                .Where(x => x.IsExpense == expenses)
                .ToDictionary(x => x.CategoryId, x => Math.Abs(x.Total));

            var result = new List<CategoryTotal>();
            foreach (var category in categories)
            {
                // A custom category groups whole built-in categories, so its total is theirs.
                var sum = category.IsBuiltIn
                    ? byBaseCategory.GetValueOrDefault(category.Id)
                    : category.BaseCategoryIds.Sum(id => byBaseCategory.GetValueOrDefault(id));
                if (sum != 0)
                {
                    var percentage = grandTotal == 0 ? 0 : (double)(sum / grandTotal * 100);
                    result.Add(new CategoryTotal(category.Id, category.Name, category.IsBuiltIn, sum, percentage));
                }
            }
            return result.OrderByDescending(c => c.IsBuiltIn).ThenByDescending(c => c.Total).ToList();
        }

        return new Overview(from, totalExpenses, totalIncome, ByCategory(true, totalExpenses), ByCategory(false, totalIncome));
    }

    public async Task<CategoryTransactions> GetCategoryTransactionsAsync(
        Guid userId, CategoryItem category, int pageNumber, int pageSize, CancellationToken cancellationToken = default)
    {
        var from = PeriodStart();
        List<Guid> baseIds = category.IsBuiltIn ? [category.Id] : [.. category.BaseCategoryIds];
        var query = Counted(userId)
            .Where(t => t.Date >= from && baseIds.Contains(t.CategoryId));

        var totalCount = await query.CountAsync(cancellationToken);
        var pageCount = Math.Max(1, (totalCount + pageSize - 1) / pageSize);
        pageNumber = Math.Clamp(pageNumber, 1, pageCount);

        var items = await query
            .OrderByDescending(t => t.Date)
            .ThenByDescending(t => t.Id)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new TransactionItem(t.Id, t.Description, t.Amount, t.Date, t.CategoryId, t.IsManuallyCategorized))
            .ToListAsync(cancellationToken);

        var byDescription = await query
            .GroupBy(t => new { t.Description, IsExpense = t.Amount < 0 })
            .Select(g => new { g.Key.Description, g.Key.IsExpense, Total = g.Sum(t => t.Amount) })
            .ToListAsync(cancellationToken);

        return new CategoryTransactions(
            category,
            from,
            items,
            pageNumber,
            pageSize,
            totalCount,
            TopSlices(byDescription.Where(x => x.IsExpense).Select(x => new LabeledAmount(x.Description, -x.Total))),
            TopSlices(byDescription.Where(x => !x.IsExpense).Select(x => new LabeledAmount(x.Description, x.Total))));
    }

    /// <summary>
    /// Moves a transaction to another built-in category and marks it as categorized by hand.
    /// </summary>
    public async Task<OperationResult> ChangeCategoryAsync(
        Guid userId, Guid transactionId, Guid categoryId, CancellationToken cancellationToken = default)
    {
        var isBuiltIn = await db.Categories.AnyAsync(c => c.Id == categoryId && c.IsBuiltIn, cancellationToken);
        if (!isBuiltIn)
        {
            return OperationResult.Invalid("Виберіть одну з базових категорій.");
        }

        var updated = await db.Transactions
            .Where(t => t.Id == transactionId && t.UserId == userId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(t => t.CategoryId, categoryId)
                    .SetProperty(t => t.IsManuallyCategorized, true),
                cancellationToken);
        return updated == 0 ? OperationResult.NotFound("Транзакцію не знайдено.") : OperationResult.Ok;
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
