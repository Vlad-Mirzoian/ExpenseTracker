using ExpenseTracker.Data;
using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services;
using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Monobank;
using ExpenseTracker.Web.Services.Rules;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseTracker.Web.Pages;

/// <summary>
/// The overview, or the transactions of one category or group. POST handlers change data and
/// redirect back to the same view (Post/Redirect/Get), with a message in TempData.
/// </summary>
public sealed class IndexModel(
    GroupService groupService,
    RuleService ruleService,
    TransactionService transactionService,
    MonobankConnectionService monobank) : PageModel
{
    public const int PageSize = 15;

    private const string SuggestionKey = "RuleSuggestion";

    /// <summary>The category in view. Kept by every form, like <see cref="GroupId"/>.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? CategoryId { get; set; }

    /// <summary>The group in view; it wins over <see cref="CategoryId"/>.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? GroupId { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    public IReadOnlyList<GroupItem> Groups { get; private set; } = [];

    public Overview? Overview { get; private set; }

    public BuiltInCategory? Category { get; private set; }

    public GroupItem? Group { get; private set; }

    /// <summary>The transactions of the category or group in view.</summary>
    public TransactionPage? Transactions { get; private set; }

    /// <summary>After a category was changed by hand: an offer to do the same for similar operations.</summary>
    public RuleSuggestion? Suggestion { get; private set; }

    /// <summary>The background sync state; <c>null</c> without a Monobank connection.</summary>
    public MonobankStatus? Monobank { get; private set; }

    /// <summary>Series for wwwroot/js/charts.js, keyed by the <c>data-series</c> attribute of a canvas.</summary>
    public Dictionary<string, ChartSeries> ChartData { get; } = [];

    /// <summary>The page number for links and forms; omitted on the first page.</summary>
    public int? PageNumberRoute => PageNumber > 1 ? PageNumber : null;

    public static string CategoryName(Guid id) => BuiltInCategories.Find(id)?.Name ?? "?";

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        // Monobank is never called here: the background sync keeps the data fresh.
        var userId = User.GetUserId();
        Monobank = await monobank.GetStatusAsync(userId, cancellationToken);
        Groups = await groupService.ListAsync(userId, cancellationToken);

        if (GroupId is { } groupId)
        {
            Group = Groups.FirstOrDefault(g => g.Id == groupId);
            if (Group is null)
            {
                return NotFound();
            }
            CategoryId = null;
            Transactions = await transactionService.GetPageAsync(userId, Group.Filter(), PageNumber, PageSize, cancellationToken);
        }
        else if (CategoryId is { } categoryId)
        {
            Category = BuiltInCategories.Find(categoryId);
            if (Category is null)
            {
                return NotFound();
            }
            Transactions = await transactionService.GetPageAsync(
                userId, t => t.CategoryId == categoryId, PageNumber, PageSize, cancellationToken);
        }

        if (Transactions is not null)
        {
            PageNumber = Transactions.PageNumber;
            ChartData["expenseByDescription"] = ChartSeries.From("expense", Transactions.ExpensesByMerchant);
            ChartData["incomeByDescription"] = ChartSeries.From("income", Transactions.IncomeByMerchant);
        }
        else
        {
            Overview = await transactionService.GetOverviewAsync(userId, Groups, cancellationToken);
            ChartData["expenseByCategory"] = ChartSeries.From("expense", Overview.ExpensesByCategory);
            ChartData["incomeByCategory"] = ChartSeries.From("income", Overview.IncomeByCategory);
        }

        // TempData keeps a Guid as a Guid.
        if (TempData[SuggestionKey] is Guid transactionId)
        {
            Suggestion = await ruleService.SuggestAsync(userId, transactionId, cancellationToken);
        }
        return Page();
    }

    public async Task<IActionResult> OnPostCreateGroupAsync(
        string? name, List<Guid>? categoryIds, string? keywords, CancellationToken cancellationToken)
    {
        var result = await groupService.CreateAsync(User.GetUserId(), name, categoryIds, keywords, cancellationToken);
        return BackToView(result, "Групу створено.");
    }

    public async Task<IActionResult> OnPostEditGroupAsync(
        Guid editGroupId, string? name, List<Guid>? categoryIds, string? keywords, CancellationToken cancellationToken)
    {
        var result = await groupService.UpdateAsync(User.GetUserId(), editGroupId, name, categoryIds, keywords, cancellationToken);
        return BackToView(result, "Групу збережено.");
    }

    public async Task<IActionResult> OnPostDeleteGroupAsync(Guid deleteGroupId, CancellationToken cancellationToken)
    {
        var result = await groupService.DeleteAsync(User.GetUserId(), deleteGroupId, cancellationToken);
        if (result.Succeeded && GroupId == deleteGroupId)
        {
            // The group in view is gone: go back to the overview.
            GroupId = null;
            PageNumber = 1;
        }
        return BackToView(result, "Групу видалено.");
    }

    public async Task<IActionResult> OnPostChangeTransactionCategoryAsync(
        Guid transactionId, Guid newCategoryId, CancellationToken cancellationToken)
    {
        var result = await transactionService.ChangeCategoryAsync(User.GetUserId(), transactionId, newCategoryId, cancellationToken);
        if (result.Succeeded)
        {
            TempData[SuggestionKey] = transactionId;
        }
        return BackToView(result, "Категорію транзакції змінено.");
    }

    public async Task<IActionResult> OnPostResetTransactionCategoryAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var result = await transactionService.ResetCategoryAsync(User.GetUserId(), transactionId, cancellationToken);
        return BackToView(result, "Категорію визначено автоматично.");
    }

    public async Task<IActionResult> OnPostCreateRuleFromTransactionAsync(Guid transactionId, CancellationToken cancellationToken)
    {
        var change = await ruleService.CreateFromTransactionAsync(User.GetUserId(), transactionId, cancellationToken);
        return BackToView(change.Result, $"Правило збережено. Оновлено операцій: {change.Recategorized}.");
    }

    public async Task<IActionResult> OnPostRefreshAsync(CancellationToken cancellationToken)
    {
        var expectedAt = await monobank.RequestRefreshAsync(User.GetUserId(), cancellationToken);
        return expectedAt is { } at
            ? BackToView(OperationResult.Ok, $"Оновлення заплановано: запит до Monobank — близько {Display.Time(at)}.")
            : BackToView(OperationResult.Invalid("Оновити неможливо: Monobank не приймає токен. Вкажіть новий у налаштуваннях."), string.Empty);
    }

    private RedirectToPageResult BackToView(OperationResult result, string successMessage)
    {
        if (result.Succeeded)
        {
            TempData["Success"] = successMessage;
        }
        else
        {
            TempData["Error"] = result.Error;
        }
        return RedirectToPage(new { categoryId = GroupId is null ? CategoryId : null, groupId = GroupId, pageNumber = PageNumberRoute });
    }
}

public sealed record ChartSeries(string Kind, IReadOnlyList<string> Labels, IReadOnlyList<decimal> Values)
{
    public static ChartSeries From(string kind, IEnumerable<LabeledAmount> amounts)
    {
        var list = amounts.ToList();
        return new ChartSeries(kind, list.Select(a => a.Label).ToList(), list.Select(a => a.Amount).ToList());
    }

    public static ChartSeries From(string kind, IEnumerable<TotalItem> totals)
    {
        var list = totals.ToList();
        return new ChartSeries(kind, list.Select(t => t.Name).ToList(), list.Select(t => t.Total).ToList());
    }
}
