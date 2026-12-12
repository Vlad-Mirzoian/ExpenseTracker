using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services;
using ExpenseTracker.Web.Services.Categories;
using ExpenseTracker.Web.Services.Monobank;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseTracker.Web.Pages;

/// <summary>
/// The overview («Усі») or the transactions of one category. POST handlers change data and
/// redirect back to the same view (Post/Redirect/Get), with a message in TempData.
/// </summary>
public sealed class IndexModel(
    CategoryService categoryService,
    TransactionService transactionService,
    MonobankConnectionService monobank) : PageModel
{
    public const int PageSize = 15;

    /// <summary>The category in view; <c>null</c> for the overview. Kept by every form.</summary>
    [BindProperty(SupportsGet = true)]
    public Guid? CategoryId { get; set; }

    [BindProperty(SupportsGet = true)]
    public int PageNumber { get; set; } = 1;

    public IReadOnlyList<CategoryItem> Categories { get; private set; } = [];

    public IEnumerable<CategoryItem> BaseCategories => Categories.Where(c => c.IsBuiltIn);

    public Overview? Overview { get; private set; }

    public CategoryTransactions? CategoryView { get; private set; }

    /// <summary>The background sync state; <c>null</c> without a Monobank connection.</summary>
    public MonobankStatus? Monobank { get; private set; }

    /// <summary>Series for wwwroot/js/charts.js, keyed by the <c>data-series</c> attribute of a canvas.</summary>
    public Dictionary<string, ChartSeries> ChartData { get; } = [];

    /// <summary>The page number for links and forms; omitted on the first page.</summary>
    public int? PageNumberRoute => PageNumber > 1 ? PageNumber : null;

    public async Task<IActionResult> OnGetAsync(CancellationToken cancellationToken)
    {
        // Monobank is never called here: the background sync keeps the data fresh.
        var userId = User.GetUserId();
        Monobank = await monobank.GetStatusAsync(userId, cancellationToken);

        Categories = await categoryService.GetVisibleAsync(userId, cancellationToken);
        if (CategoryId is { } categoryId)
        {
            var category = Categories.FirstOrDefault(c => c.Id == categoryId);
            if (category is null)
            {
                return NotFound();
            }

            CategoryView = await transactionService.GetCategoryTransactionsAsync(
                userId, category, PageNumber, PageSize, cancellationToken);
            PageNumber = CategoryView.PageNumber;
            ChartData["expenseByDescription"] = ChartSeries.From("expense", CategoryView.ExpensesByDescription);
            ChartData["incomeByDescription"] = ChartSeries.From("income", CategoryView.IncomeByDescription);
        }
        else
        {
            Overview = await transactionService.GetOverviewAsync(userId, Categories, cancellationToken);
            ChartData["expenseByCategory"] = ChartSeries.From("expense", Overview.Expenses.Where(c => c.IsBuiltIn));
            ChartData["incomeByCategory"] = ChartSeries.From("income", Overview.Income.Where(c => c.IsBuiltIn));
        }
        return Page();
    }

    public async Task<IActionResult> OnPostCreateCategoryAsync(
        string? name, List<Guid>? baseCategoryIds, CancellationToken cancellationToken)
    {
        var result = await categoryService.CreateAsync(User.GetUserId(), name, baseCategoryIds, cancellationToken);
        return BackToView(result, "Категорію створено.");
    }

    public async Task<IActionResult> OnPostEditCategoryAsync(
        Guid editCategoryId, string? name, List<Guid>? baseCategoryIds, CancellationToken cancellationToken)
    {
        var result = await categoryService.UpdateAsync(User.GetUserId(), editCategoryId, name, baseCategoryIds, cancellationToken);
        return BackToView(result, "Категорію збережено.");
    }

    public async Task<IActionResult> OnPostDeleteCategoryAsync(Guid deleteCategoryId, CancellationToken cancellationToken)
    {
        var result = await categoryService.DeleteAsync(User.GetUserId(), deleteCategoryId, cancellationToken);
        if (result.Succeeded && CategoryId == deleteCategoryId)
        {
            // The category in view is gone: go back to the overview.
            CategoryId = null;
            PageNumber = 1;
        }
        return BackToView(result, "Категорію видалено.");
    }

    public async Task<IActionResult> OnPostChangeTransactionCategoryAsync(
        Guid transactionId, Guid newCategoryId, CancellationToken cancellationToken)
    {
        var result = await transactionService.ChangeCategoryAsync(User.GetUserId(), transactionId, newCategoryId, cancellationToken);
        return BackToView(result, "Категорію транзакції змінено.");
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
        return RedirectToPage(new { categoryId = CategoryId, pageNumber = PageNumberRoute });
    }
}

public sealed record ChartSeries(string Kind, IReadOnlyList<string> Labels, IReadOnlyList<decimal> Values)
{
    public static ChartSeries From(string kind, IEnumerable<LabeledAmount> amounts)
    {
        var list = amounts.ToList();
        return new ChartSeries(kind, list.Select(a => a.Label).ToList(), list.Select(a => a.Amount).ToList());
    }

    public static ChartSeries From(string kind, IEnumerable<CategoryTotal> totals)
    {
        var list = totals.ToList();
        return new ChartSeries(kind, list.Select(t => t.Name).ToList(), list.Select(t => t.Total).ToList());
    }
}
