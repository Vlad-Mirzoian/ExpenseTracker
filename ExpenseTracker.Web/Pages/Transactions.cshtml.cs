using System.Globalization;
using ExpenseTracker.Data;
using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services;
using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Rules;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Net.Http.Headers;

namespace ExpenseTracker.Web.Pages;

/// <summary>
/// The operations, filtered by the query string, so that a filtered list can be bookmarked and
/// shared. With htmx the filters update only the results; without JavaScript the form reloads the
/// page. A category or a group in the filters also shows where its money went and its months.
/// POST handlers change an operation and come back to the same list: with htmx at once, with a
/// short message; without it by Post/Redirect/Get.
/// </summary>
public sealed class TransactionsModel(
    GroupService groupService,
    RuleService ruleService,
    TransactionService transactionService,
    TimeProvider time) : PageModel
{
    public const int PageSize = 25;

    private const string SuggestionKey = "RuleSuggestion";

    private Period? period;

    /// <summary>A preset, a month such as <c>2026-11</c>, or <c>custom</c> with <see cref="From"/> and <see cref="To"/>. All by default.</summary>
    [BindProperty(SupportsGet = true, Name = "period")]
    public string? PeriodKey { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    /// <summary>Text in the description or the counterparty.</summary>
    [BindProperty(SupportsGet = true, Name = "q")]
    public string? Search { get; set; }

    /// <summary>One merchant, as the merchant lists link to it: the description as a whole.</summary>
    [BindProperty(SupportsGet = true)]
    public string? Merchant { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? CategoryId { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? GroupId { get; set; }

    [BindProperty(SupportsGet = true)]
    public Guid? AccountId { get; set; }

    [BindProperty(SupportsGet = true)]
    public MoneyDirection? Direction { get; set; }

    [BindProperty(SupportsGet = true)]
    public decimal? MinAmount { get; set; }

    [BindProperty(SupportsGet = true)]
    public decimal? MaxAmount { get; set; }

    [BindProperty(SupportsGet = true)]
    public TransactionSort? Sort { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    public DateOnly Today => Kyiv.Today(time);

    public Period Period => period ??= Period.Parse(PeriodKey, From, To, Today, Period.AllTime);

    public IReadOnlyList<GroupItem> Groups { get; private set; } = [];

    /// <summary>The accounts counted in the statistics: the only ones listed here.</summary>
    public IReadOnlyList<AccountOption> Accounts { get; private set; } = [];

    public BuiltInCategory? Category { get; private set; }

    public GroupItem? Group { get; private set; }

    public TransactionPage Transactions { get; private set; } = null!;

    /// <summary>After a category was changed by hand: an offer to do the same for similar operations.</summary>
    public RuleSuggestion? Suggestion { get; private set; }

    /// <summary>
    /// The offer shows in the changed row, where the user is looking, when htmx kept the page in
    /// place and the row is still in the list. A reloaded page opens at the top, so there it is above the list.
    /// </summary>
    public bool SuggestionInRow => Suggestion is { } suggestion
                                   && Request.IsHtmx()
                                   && Transactions.Items.Any(t => t.Id == suggestion.TransactionId);

    public SidebarState Sidebar { get; private set; } = null!;

    /// <summary>The months of the category or group in view.</summary>
    public TrendChart? Trend { get; private set; }

    public string Heading => Group?.Name ?? Category?.Name ?? MerchantName ?? (HasFilters ? "Знайдені операції" : "Усі операції");

    /// <summary>The merchant in view, as the bank writes it.</summary>
    public string? MerchantName => string.IsNullOrWhiteSpace(Merchant)
        ? null
        : Transactions?.Items.FirstOrDefault()?.Description is { Length: > 0 } description ? description : Merchant.Trim();

    /// <summary>Any filter but the period is set.</summary>
    public bool HasFilters => FilterValues().Count > 0;

    public static string CategoryName(Guid id) => BuiltInCategories.Find(id)?.Name ?? "?";

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        if (await LoadAsync(cancellationToken) is { } notFound)
        {
            return notFound;
        }

        // TempData keeps a Guid as a Guid.
        if (TempData[SuggestionKey] is Guid transactionId)
        {
            Suggestion = await ruleService.SuggestAsync(User.GetUserId(), transactionId, cancellationToken);
        }

        // The same address gives the whole page or, to htmx, only the results.
        Response.Headers.Vary = "HX-Request";
        return Request.IsHtmx() ? Partial("_TransactionResults", this) : Page();
    }

    /// <summary>
    /// Every operation of the list, with its filters and order but without pages, as a CSV file.
    /// </summary>
    public async Task<IActionResult> OnGetExportAsync(CancellationToken cancellationToken)
    {
        if (await ReadFiltersAsync(cancellationToken) is { } notFound)
        {
            return notFound;
        }

        var name = Period.From is { } from
            ? $"operations-{Period.Iso(from)}-{Period.Iso(Period.To)}.csv"
            : $"operations-until-{Period.Iso(Period.To)}.csv";
        Response.ContentType = TransactionCsv.ContentType;
        Response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = name }.ToString();
        Response.Headers.CacheControl = "no-store";
        await TransactionCsv.WriteAsync(
            Response.Body, transactionService.ExportAsync(User.GetUserId(), Query(pageNumber: 1)), Groups, cancellationToken);
        return new EmptyResult();
    }

    /// <summary>This list again, as a CSV file.</summary>
    public string ExportLink => Url.Page("/Transactions", "Export", RouteValues().ToRouteValueDictionary())!;

    public async Task<IActionResult> OnPostChangeTransactionCategoryAsync(
        Guid transactionId, Guid newCategoryId, CancellationToken cancellationToken)
    {
        var result = await transactionService.ChangeCategoryAsync(User.GetUserId(), transactionId, newCategoryId, cancellationToken);
        return await AfterChangeAsync(result, "Категорію транзакції змінено.", result.Succeeded ? transactionId : null, cancellationToken);
    }

    public async Task<IActionResult> OnPostResetTransactionCategoryAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var result = await transactionService.ResetCategoryAsync(User.GetUserId(), transactionId, cancellationToken);
        return await AfterChangeAsync(result, "Категорію визначено автоматично.", null, cancellationToken);
    }

    public async Task<IActionResult> OnPostCreateRuleFromTransactionAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var change = await ruleService.CreateFromTransactionAsync(User.GetUserId(), transactionId, cancellationToken);
        return await AfterChangeAsync(change.Result, $"Правило збережено. Оновлено операцій: {change.Recategorized}.", null, cancellationToken);
    }

    /// <summary>The list with the filters of the request; <c>NotFound</c> for a group or category that does not exist.</summary>
    private async Task<IActionResult?> LoadAsync(CancellationToken cancellationToken)
    {
        if (await ReadFiltersAsync(cancellationToken) is { } notFound)
        {
            return notFound;
        }

        Transactions = await transactionService.GetPageAsync(User.GetUserId(), Query(PageNumber), cancellationToken);
        PageNumber = Transactions.PageNumber;

        if (Transactions.Months.Count > 0)
        {
            Trend = new TrendChart("trend", Transactions.Months, Transactions.Months
                .Select(m => Url.Page("/Transactions", Period.ForMonth(m.Month.Year, m.Month.Month, Today).RouteValues.With([.. FilterValues()]))!)
                .ToList());
        }
        Sidebar = new SidebarState(Groups, Period, Section.Transactions, CategoryId, GroupId);
        return null;
    }

    /// <summary>
    /// Checks the filters of the request against the user's groups and accounts; <c>NotFound</c>
    /// for a group or category that does not exist. An account that is not counted is dropped.
    /// </summary>
    private async Task<IActionResult?> ReadFiltersAsync(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        Groups = await groupService.ListAsync(userId, cancellationToken);
        Accounts = await transactionService.CountedAccountsAsync(userId, cancellationToken);

        if (GroupId is { } groupId && (Group = Groups.FirstOrDefault(g => g.Id == groupId)) is null)
        {
            return NotFound();
        }
        if (CategoryId is { } categoryId && (Category = BuiltInCategories.Find(categoryId)) is null)
        {
            return NotFound();
        }
        if (AccountId is { } accountId && Accounts.All(a => a.Id != accountId))
        {
            AccountId = null;
        }
        NormalizeAmounts();
        return null;
    }

    private TransactionQuery Query(int pageNumber) => new(
        Period,
        Search,
        Merchant,
        CategoryId,
        Group,
        AccountId,
        Direction ?? MoneyDirection.All,
        MinAmount,
        MaxAmount,
        Sort ?? TransactionSort.Newest,
        pageNumber,
        PageSize,
        WithBreakdown: Category is not null || Group is not null || !string.IsNullOrWhiteSpace(Merchant));

    /// <summary>
    /// After a change: to htmx the list as it is now, with the message in a toast; otherwise back
    /// to the list with the message in TempData. <paramref name="suggestFor"/> is an operation whose
    /// category was changed by hand, for the offer of a rule.
    /// </summary>
    private async Task<IActionResult> AfterChangeAsync(
        OperationResult result, string successMessage, Guid? suggestFor, CancellationToken cancellationToken)
    {
        if (!Request.IsHtmx())
        {
            if (suggestFor is { } changed)
            {
                TempData[SuggestionKey] = changed;
            }
            return BackToList(result, successMessage);
        }

        if (await LoadAsync(cancellationToken) is not null)
        {
            // The list cannot come back as it was: its group was deleted meanwhile, e.g. in
            // another tab. The change is made; show the operations of the period.
            Flash(result, successMessage);
            Response.Headers["HX-Redirect"] = Url.Page("/Transactions", Period.RouteValues.ToRouteValueDictionary());
            return new EmptyResult();
        }
        if (suggestFor is { } transactionId)
        {
            Suggestion = await ruleService.SuggestAsync(User.GetUserId(), transactionId, cancellationToken);
        }
        Response.Toast(result.Succeeded ? successMessage : result.Error ?? "Не вдалося зберегти зміну.", isError: !result.Succeeded);
        return Partial("_TransactionResults", this);
    }

    /// <summary>The query that shows this list again, on page <paramref name="pageNumber"/>.</summary>
    public Dictionary<string, string> RouteValues(int? pageNumber = null)
    {
        var values = Period.RouteValues.With([.. FilterValues()]);
        if (pageNumber > 1)
        {
            values["pageNumber"] = pageNumber.Value.ToString(CultureInfo.InvariantCulture);
        }
        return values;
    }

    /// <summary>The list with <paramref name="extra"/> filters changed, from its first page.</summary>
    public string Link(params (string Key, string? Value)[] extra) => Url.Page("/Transactions", RouteValues().With(extra))!;

    /// <summary>The operations of one merchant with the other filters kept; none for operations without a description.</summary>
    public string? MerchantLink(MerchantTotal merchant) => merchant.Key.Length > 0 ? Link(("merchant", merchant.Key)) : null;

    /// <summary>The filters other than the period, as query parameters.</summary>
    private List<(string Key, string? Value)> FilterValues()
    {
        var values = new List<(string Key, string? Value)>
        {
            ("q", Search?.Trim()),
            ("merchant", Merchant?.Trim()),
            ("categoryId", CategoryId?.ToString()),
            ("groupId", GroupId?.ToString()),
            ("accountId", AccountId?.ToString()),
            ("direction", Direction is { } direction and not MoneyDirection.All ? direction.ToString().ToLowerInvariant() : null),
            ("minAmount", MinAmount?.ToString(CultureInfo.InvariantCulture)),
            ("maxAmount", MaxAmount?.ToString(CultureInfo.InvariantCulture)),
            ("sort", Sort is { } sort and not TransactionSort.Newest ? sort.ToString().ToLowerInvariant() : null),
        };
        return values.Where(v => !string.IsNullOrEmpty(v.Value)).ToList();
    }

    private void NormalizeAmounts()
    {
        MinAmount = MinAmount is { } min ? Math.Abs(min) : null;
        MaxAmount = MaxAmount is { } max ? Math.Abs(max) : null;
        if (MinAmount > MaxAmount)
        {
            (MinAmount, MaxAmount) = (MaxAmount, MinAmount);
        }
    }

    private RedirectToPageResult BackToList(OperationResult result, string successMessage)
    {
        Flash(result, successMessage);
        return RedirectToPage(RouteValues(PageNumber).ToRouteValueDictionary());
    }

    /// <summary>The message for the next page that is loaded whole.</summary>
    private void Flash(OperationResult result, string successMessage)
    {
        if (result.Succeeded)
        {
            TempData["Success"] = successMessage;
        }
        else
        {
            TempData["Error"] = result.Error;
        }
    }
}
