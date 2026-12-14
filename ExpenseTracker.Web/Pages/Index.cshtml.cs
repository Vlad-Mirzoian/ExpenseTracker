using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Monobank;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseTracker.Web.Pages;

/// <summary>
/// The overview of a period (the current month by default): totals against the period before,
/// categories, merchants, groups and the months. Operations are listed by /Transactions.
/// </summary>
public sealed class IndexModel(
    GroupService groupService,
    TransactionService transactionService,
    MonobankConnectionService monobank,
    TimeProvider time) : PageModel
{
    private Period? period;

    /// <summary>A preset, a month such as <c>2026-11</c>, or <c>custom</c> with <see cref="From"/> and <see cref="To"/>.</summary>
    [BindProperty(SupportsGet = true, Name = "period")]
    public string? PeriodKey { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? From { get; set; }

    [BindProperty(SupportsGet = true)]
    public DateOnly? To { get; set; }

    public DateOnly Today => Kyiv.Today(time);

    public Period Period => period ??= Period.Parse(PeriodKey, From, To, Today, Period.ThisMonth);

    public Overview Overview { get; private set; } = null!;

    public SidebarState Sidebar { get; private set; } = null!;

    public TrendChart? Trend { get; private set; }

    /// <summary>The background sync state; <c>null</c> without a Monobank connection.</summary>
    public MonobankStatus? Monobank { get; private set; }

    /// <summary>The page waited for data that has come since: the numbers on it are old.</summary>
    public bool SyncFinished { get; private set; }

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        // Monobank is never called here: the background sync keeps the data fresh.
        var userId = User.GetUserId();
        Monobank = await monobank.GetStatusAsync(userId, cancellationToken);
        var groups = await groupService.ListAsync(userId, cancellationToken);
        Overview = await transactionService.GetOverviewAsync(userId, Period, groups, cancellationToken);
        Sidebar = new SidebarState(groups, Period, Section.Overview);
        if (Overview.Months.Count > 0)
        {
            Trend = new TrendChart("trend", Overview.Months, Overview.Months
                .Select(m => Url.Page("/Index", Period.ForMonth(m.Month.Year, m.Month.Month, Today).RouteValues.With())!)
                .ToList());
        }
        return Page();
    }

    /// <summary>
    /// For htmx, every 30 seconds while data is on its way (see _SyncStatus): the sync state again.
    /// <paramref name="waited"/> says the page shows the state from before.
    /// </summary>
    public async Task<IActionResult> OnGetSyncStatusAsync(bool waited, CancellationToken cancellationToken)
    {
        Monobank = await monobank.GetStatusAsync(User.GetUserId(), cancellationToken);
        SyncFinished = waited && Monobank is { InProgress: false, TokenInvalid: false };
        return Partial("_SyncStatus", this);
    }

    /// <summary>The operations of the period, filtered by <paramref name="extra"/>.</summary>
    public string TransactionsUrl(params (string Key, string? Value)[] extra) =>
        Url.Page("/Transactions", Period.RouteValues.With(extra))!;

    /// <summary>The operations of one merchant in the period; none for operations without a description.</summary>
    public string? MerchantUrl(MerchantTotal merchant) => merchant.Key.Length > 0 ? TransactionsUrl(("merchant", merchant.Key)) : null;

    public async Task<IActionResult> OnPostRefreshAsync(CancellationToken cancellationToken)
    {
        var expectedAt = await monobank.RequestRefreshAsync(User.GetUserId(), cancellationToken);
        if (expectedAt is { } at)
        {
            TempData["Success"] = $"Оновлення заплановано: запит до Monobank — близько {Display.Time(at)}.";
        }
        else
        {
            TempData["Error"] = "Оновити неможливо: Monobank не приймає токен. Вкажіть новий у налаштуваннях.";
        }
        return RedirectToPage(Period.RouteValues.ToRouteValueDictionary());
    }
}
