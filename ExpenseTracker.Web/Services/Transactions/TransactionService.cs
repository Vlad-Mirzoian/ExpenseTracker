using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Services.Categorization;
using ExpenseTracker.Web.Services.Groups;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Web.Services.Transactions;

/// <param name="Amount">The spending (or the income) of the category in the period, refunds taken off.</param>
public sealed record CategoryTotal(BuiltInCategory Category, decimal Amount, decimal Refunds);

public sealed record GroupTotal(GroupItem Group, Totals Totals);

/// <param name="Key">The normalized description shared by the merchant's operations.</param>
/// <param name="Name">One of the descriptions as the bank gives them.</param>
/// <param name="Amount">Spent, refunds taken off.</param>
public sealed record MerchantTotal(string Key, string Name, decimal Amount, int Count);

/// <param name="Month">The first day of the month.</param>
public sealed record MonthTotal(DateOnly Month, Totals Totals);

/// <param name="Previous">The period to compare with; <c>null</c> when the period has no first day.</param>
/// <param name="FirstDay">The day of the oldest counted operation, whatever the period.</param>
/// <param name="Expenses">Categories add up to the total; groups may overlap.</param>
/// <param name="Merchants">The merchants with the most spending.</param>
/// <param name="Months">Up to 12 months up to the end of the period, from the first month with data.</param>
public sealed record Overview(
    Period Period,
    Period? Previous,
    DateOnly? FirstDay,
    Totals Totals,
    Totals? PreviousTotals,
    IReadOnlyList<CategoryTotal> Expenses,
    IReadOnlyList<CategoryTotal> Income,
    IReadOnlyList<GroupTotal> Groups,
    IReadOnlyList<MerchantTotal> Merchants,
    IReadOnlyList<MonthTotal> Months)
{
    public bool IsEmpty => Expenses.Count == 0 && Income.Count == 0;
}

/// <summary>The direction of the money in an operation, whatever its category.</summary>
public enum MoneyDirection
{
    All,
    Out,
    In,
}

public enum TransactionSort
{
    Newest,
    Oldest,
    Largest,
}

/// <summary>Which operations to list. Every filter is optional except the period.</summary>
/// <param name="Search">Text in the description or the counterparty, in any case and with any punctuation.</param>
/// <param name="Merchant">One merchant: a description as a whole, in any case and with any punctuation (see <see cref="MerchantTotal.Key"/>).</param>
/// <param name="MinAmount">The smallest amount, money in or out alike.</param>
/// <param name="WithBreakdown">Also count the top merchants and the months, as for a category or group.</param>
public sealed record TransactionQuery(
    Period Period,
    string? Search = null,
    string? Merchant = null,
    Guid? CategoryId = null,
    GroupItem? Group = null,
    Guid? AccountId = null,
    MoneyDirection Direction = MoneyDirection.All,
    decimal? MinAmount = null,
    decimal? MaxAmount = null,
    TransactionSort Sort = TransactionSort.Newest,
    int PageNumber = 1,
    int PageSize = 25,
    bool WithBreakdown = false);

public sealed record TransactionItem(
    Guid Id,
    string Description,
    decimal Amount,
    DateTimeOffset Date,
    Guid CategoryId,
    bool IsManuallyCategorized,
    Guid? CategoryRuleId,
    string SearchText,
    string AccountTitle);

/// <param name="Totals">Of all the operations found, not only the page.</param>
/// <param name="Merchants">Only with <see cref="TransactionQuery.WithBreakdown"/>.</param>
/// <param name="Months">Only with <see cref="TransactionQuery.WithBreakdown"/>: the 12 months up to the end of the period.</param>
public sealed record TransactionPage(
    IReadOnlyList<TransactionItem> Items,
    int PageNumber,
    int PageSize,
    int TotalCount,
    Totals Totals,
    IReadOnlyList<MerchantTotal> Merchants,
    IReadOnlyList<MonthTotal> Months)
{
    public int PageCount => Math.Max(1, (TotalCount + PageSize - 1) / PageSize);

    public bool HasPrevious => PageNumber > 1;

    public bool HasNext => PageNumber < PageCount;
}

public sealed record AccountOption(Guid Id, string Title);

/// <summary>An operation as <see cref="TransactionCsv"/> writes it.</summary>
public sealed record ExportRow(
    DateTimeOffset Date,
    string AccountTitle,
    int AccountCurrencyCode,
    string Description,
    decimal Amount,
    decimal OperationAmount,
    int OperationCurrencyCode,
    Guid CategoryId,
    string SearchText,
    int? MccCode,
    string? Comment,
    string? CounterName,
    bool Hold);

/// <summary>
/// Reads and recategorizes the user's transactions. Only accounts counted in the statistics are
/// read (see BankAccount.IncludeInStats), without the transfers between them. Totals are computed
/// by the database and counted by <see cref="Ledger"/>.
/// </summary>
public sealed class TransactionService(AppDbContext db, CategorizationService categorization)
{
    public const int TrendMonths = 12;

    public const int MerchantCount = 10;

    public const string NotFoundMessage = "Транзакцію не знайдено.";

    public async Task<Overview> GetOverviewAsync(
        Guid userId, Period period, IReadOnlyList<GroupItem> groups, CancellationToken cancellationToken = default)
    {
        var counted = Counted(userId);
        var firstDay = await FirstDayAsync(counted, cancellationToken);
        var current = Within(counted, period);

        // A group takes categories and keywords: with keywords, the sums are read by description
        // too, and each group adds up the rows it matches.
        var rows = groups.Any(g => g.Keywords.Count > 0)
            ? await current
                .GroupBy(t => new { t.CategoryId, t.SearchText, MoneyIn = t.Amount > 0 })
                .Select(g => new Row(g.Key.CategoryId, g.Key.SearchText, g.Key.MoneyIn, g.Sum(t => t.Amount)))
                .ToListAsync(cancellationToken)
            : await RowsAsync(current, cancellationToken);
        var byCategory = ByCategory(rows);

        var previous = period.Previous();
        Totals? previousTotals = previous is null
            ? null
            : Totals.Sum(ByCategory(await RowsAsync(Within(counted, previous), cancellationToken)).Values);

        List<CategoryTotal> List(Func<Totals, bool> include, Func<Totals, decimal> amount) => byCategory
            .Where(pair => include(pair.Value) && BuiltInCategories.Find(pair.Key) is not null)
            .Select(pair => new CategoryTotal(BuiltInCategories.Find(pair.Key)!, amount(pair.Value), pair.Value.Refunds))
            .OrderByDescending(c => c.Amount)
            .ThenBy(c => c.Category.Name, StringComparer.Ordinal)
            .ToList();

        var groupTotals = groups
            .Select(g => new GroupTotal(g, Totals.Sum(rows
                .Where(r => g.Matches(r.CategoryId, r.SearchText))
                .Select(r => Ledger.Count(r.CategoryId, r.MoneyIn, r.Sum)))))
            .ToList();

        var spending = Ledger.SpendingCategoryIds;
        return new Overview(
            period,
            previous,
            firstDay,
            Totals.Sum(byCategory.Values),
            previousTotals,
            List(t => t.Expenses != 0 || t.Refunds != 0, t => t.Expenses),
            List(t => t.Income != 0, t => t.Income),
            groupTotals,
            await MerchantsAsync(current.Where(t => spending.Contains(t.CategoryId)), cancellationToken),
            await MonthsAsync(counted, period.To, firstDay, cancellationToken));
    }

    /// <summary>A page of the operations that match <paramref name="query"/>, with their totals.</summary>
    public async Task<TransactionPage> GetPageAsync(Guid userId, TransactionQuery query, CancellationToken cancellationToken = default)
    {
        var counted = Counted(userId);
        var filtered = Filter(counted, query);
        var found = Within(filtered, query.Period);

        var totalCount = await found.CountAsync(cancellationToken);
        var pageCount = Math.Max(1, (totalCount + query.PageSize - 1) / query.PageSize);
        var pageNumber = Math.Clamp(query.PageNumber, 1, pageCount);

        var items = await Sort(found, query.Sort)
            .Skip((pageNumber - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(t => new TransactionItem(
                t.Id, t.Description, t.Amount, t.Date, t.CategoryId, t.IsManuallyCategorized, t.CategoryRuleId, t.SearchText, t.Account.Title))
            .ToListAsync(cancellationToken);
        var totals = Totals.Sum(ByCategory(await RowsAsync(found, cancellationToken)).Values);

        IReadOnlyList<MerchantTotal> merchants = [];
        IReadOnlyList<MonthTotal> months = [];
        if (query.WithBreakdown && totalCount > 0)
        {
            // One merchant needs no list of merchants.
            merchants = string.IsNullOrWhiteSpace(query.Merchant) ? await MerchantsAsync(found, cancellationToken) : [];
            months = await MonthsAsync(filtered, query.Period.To, await FirstDayAsync(counted, cancellationToken), cancellationToken);
        }
        return new TransactionPage(items, pageNumber, query.PageSize, totalCount, totals, merchants, months);
    }

    /// <summary>
    /// Every operation that matches <paramref name="query"/>, in its order and without pages, read
    /// one by one so that a long history is not held in memory.
    /// </summary>
    public IAsyncEnumerable<ExportRow> ExportAsync(Guid userId, TransactionQuery query) =>
        Sort(Within(Filter(Counted(userId), query), query.Period), query.Sort)
            .Select(ToExportRow)
            .AsAsyncEnumerable();

    /// <summary>
    /// Every operation the user has, newest first: also those of accounts that are not counted and
    /// the transfers between counted ones, which the lists leave out. For keeping the data.
    /// </summary>
    public IAsyncEnumerable<ExportRow> ExportAllAsync(Guid userId) =>
        Sort(db.Transactions.Where(t => t.UserId == userId), TransactionSort.Newest)
            .Select(ToExportRow)
            .AsAsyncEnumerable();

    private static readonly System.Linq.Expressions.Expression<Func<Transaction, ExportRow>> ToExportRow = t => new ExportRow(
        t.Date, t.Account.Title, t.Account.CurrencyCode, t.Description, t.Amount, t.OperationAmount, t.OperationCurrencyCode,
        t.CategoryId, t.SearchText, t.MccCode, t.Comment, t.CounterName, t.Hold);

    /// <summary>The counted operations of a group over the whole history, e.g. one not saved yet.</summary>
    public Task<int> CountAsync(Guid userId, GroupItem group, CancellationToken cancellationToken = default) =>
        Counted(userId).Where(group.Filter()).CountAsync(cancellationToken);

    /// <summary>The accounts counted in the statistics, for the account filter.</summary>
    public async Task<IReadOnlyList<AccountOption>> CountedAccountsAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await db.BankAccounts
            .Where(a => a.UserId == userId && a.IncludeInStats)
            .OrderBy(a => a.Kind)
            .ThenBy(a => a.Title)
            .Select(a => new AccountOption(a.Id, a.Title))
            .ToListAsync(cancellationToken);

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

    private static IQueryable<Transaction> Within(IQueryable<Transaction> query, Period period)
    {
        var end = period.End;
        query = query.Where(t => t.Date < end);
        return period.Start is { } start ? query.Where(t => t.Date >= start) : query;
    }

    /// <summary>Every filter of <paramref name="query"/> but the period.</summary>
    private static IQueryable<Transaction> Filter(IQueryable<Transaction> transactions, TransactionQuery query)
    {
        var search = MerchantText.Normalize(query.Search ?? string.Empty);
        if (search.Length > 0)
        {
            transactions = transactions.Where(t => t.SearchText.Contains(search));
        }
        var merchant = MerchantText.Normalize(query.Merchant ?? string.Empty);
        if (merchant.Length > 0)
        {
            transactions = transactions.Where(t => t.MerchantKey == merchant);
        }
        if (query.CategoryId is { } categoryId)
        {
            transactions = transactions.Where(t => t.CategoryId == categoryId);
        }
        if (query.Group is { } group)
        {
            transactions = transactions.Where(group.Filter());
        }
        if (query.AccountId is { } accountId)
        {
            transactions = transactions.Where(t => t.AccountId == accountId);
        }
        transactions = query.Direction switch
        {
            MoneyDirection.Out => transactions.Where(t => t.Amount < 0),
            MoneyDirection.In => transactions.Where(t => t.Amount > 0),
            _ => transactions,
        };
        if (query.MinAmount is { } min)
        {
            transactions = transactions.Where(t => t.Amount >= min || t.Amount <= -min);
        }
        if (query.MaxAmount is { } max)
        {
            transactions = transactions.Where(t => t.Amount <= max && t.Amount >= -max);
        }
        return transactions;
    }

    private static IQueryable<Transaction> Sort(IQueryable<Transaction> transactions, TransactionSort sort) => sort switch
    {
        TransactionSort.Oldest => transactions.OrderBy(t => t.Date).ThenBy(t => t.Id),
        TransactionSort.Largest => transactions.OrderByDescending(t => Math.Abs(t.Amount)).ThenByDescending(t => t.Date).ThenByDescending(t => t.Id),
        _ => transactions.OrderByDescending(t => t.Date).ThenByDescending(t => t.Id),
    };

    private static async Task<DateOnly?> FirstDayAsync(IQueryable<Transaction> counted, CancellationToken cancellationToken) =>
        await counted.MinAsync(t => (DateTimeOffset?)t.Date, cancellationToken) is { } first ? Kyiv.DateOf(first) : null;

    private static Task<List<Row>> RowsAsync(IQueryable<Transaction> transactions, CancellationToken cancellationToken) =>
        transactions
            .GroupBy(t => new { t.CategoryId, MoneyIn = t.Amount > 0 })
            .Select(g => new Row(g.Key.CategoryId, string.Empty, g.Key.MoneyIn, g.Sum(t => t.Amount)))
            .ToListAsync(cancellationToken);

    private static Dictionary<Guid, Totals> ByCategory(IEnumerable<Row> rows) => rows
        .GroupBy(r => r.CategoryId)
        .ToDictionary(g => g.Key, g => Totals.Sum(g.Select(r => Ledger.Count(r.CategoryId, r.MoneyIn, r.Sum))));

    /// <summary>
    /// The merchants (operations with one normalized description) with the most spending: money out,
    /// minus money back in spending categories. Income categories are left out.
    /// </summary>
    private static async Task<IReadOnlyList<MerchantTotal>> MerchantsAsync(IQueryable<Transaction> transactions, CancellationToken cancellationToken)
    {
        var spending = Ledger.SpendingCategoryIds;
        var income = Ledger.IncomeCategoryIds;
        var merchants = await transactions
            .Where(t => !income.Contains(t.CategoryId) && (t.Amount < 0 || spending.Contains(t.CategoryId)))
            .GroupBy(t => t.MerchantKey)
            .Select(g => new { g.Key, Name = g.Max(t => t.Description), Amount = -g.Sum(t => t.Amount), Count = g.Count() })
            .Where(m => m.Amount > 0)
            .OrderByDescending(m => m.Amount)
            .ThenBy(m => m.Key)
            .Take(MerchantCount)
            .ToListAsync(cancellationToken);
        return merchants
            .Select(m => new MerchantTotal(m.Key, string.IsNullOrWhiteSpace(m.Name) ? "Без опису" : m.Name, m.Amount, m.Count))
            .ToList();
    }

    /// <summary>
    /// Totals by Kyiv month: up to <see cref="TrendMonths"/> months ending with the month of
    /// <paramref name="lastDay"/>, none before the month of the oldest operation.
    /// </summary>
    private static async Task<IReadOnlyList<MonthTotal>> MonthsAsync(
        IQueryable<Transaction> transactions, DateOnly lastDay, DateOnly? firstDay, CancellationToken cancellationToken)
    {
        if (firstDay is not { } oldest)
        {
            return [];
        }
        var last = new DateOnly(lastDay.Year, lastDay.Month, 1);
        var first = new DateOnly(oldest.Year, oldest.Month, 1) is var firstWithData && firstWithData > last.AddMonths(1 - TrendMonths)
            ? firstWithData
            : last.AddMonths(1 - TrendMonths);
        if (first > last)
        {
            return [];
        }

        var start = Kyiv.StartOf(first);
        var end = Kyiv.StartOf(last.AddMonths(1));
        var rows = await transactions
            .Where(t => t.Date >= start && t.Date < end)
            // In SQL: "Date" AT TIME ZONE 'Europe/Kyiv'.
            .Select(t => new { Local = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(t.Date.UtcDateTime, Kyiv.DatabaseTimeZone), t.CategoryId, t.Amount })
            .GroupBy(t => new { t.Local.Year, t.Local.Month, t.CategoryId, MoneyIn = t.Amount > 0 })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.CategoryId, g.Key.MoneyIn, Sum = g.Sum(t => t.Amount) })
            .ToListAsync(cancellationToken);

        var byMonth = rows.ToLookup(r => new DateOnly(r.Year, r.Month, 1), r => Ledger.Count(r.CategoryId, r.MoneyIn, r.Sum));
        var months = new List<MonthTotal>();
        for (var month = first; month <= last; month = month.AddMonths(1))
        {
            months.Add(new MonthTotal(month, Totals.Sum(byMonth[month])));
        }
        return months;
    }

    /// <summary>The sum of the operations of one category with one sign (and one description, for groups).</summary>
    private readonly record struct Row(Guid CategoryId, string SearchText, bool MoneyIn, decimal Sum);
}
