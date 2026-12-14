using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services;
using ExpenseTracker.Web.Services.Rules;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseTracker.Web.Pages;

/// <summary>
/// The user's category rules. Every change applies the rules to all saved operations at once.
/// </summary>
public sealed class RulesModel(RuleService ruleService) : PageModel
{
    public IReadOnlyList<RuleItem> Rules { get; private set; } = [];

    public static string MatchName(RuleMatch match) => match == RuleMatch.Equals ? "дорівнює" : "містить";

    public async Task OnGetAsync(CancellationToken cancellationToken) =>
        Rules = await ruleService.ListAsync(User.GetUserId(), cancellationToken);

    /// <param name="match">Null when the form sent something else than a known condition.</param>
    /// <summary>For the form, while the user types: how many operations the rule would take.</summary>
    public async Task<IActionResult> OnGetPreviewAsync(string? text, RuleMatch? match, CancellationToken cancellationToken)
    {
        var (count, problem) = await ruleService.PreviewAsync(User.GetUserId(), text, match, cancellationToken);
        return Partial("_MatchPreview", new MatchPreview(
            "Підходить операцій", "Правило спрацює для нових.", count, problem));
    }

    public async Task<IActionResult> OnPostCreateAsync(string? text, RuleMatch? match, Guid categoryId, CancellationToken cancellationToken)
    {
        var change = await ruleService.CreateAsync(User.GetUserId(), text, match, categoryId, cancellationToken);
        return Back(change, "Правило додано.");
    }

    public async Task<IActionResult> OnPostChangeCategoryAsync(Guid ruleId, Guid categoryId, CancellationToken cancellationToken)
    {
        var change = await ruleService.ChangeCategoryAsync(User.GetUserId(), ruleId, categoryId, cancellationToken);
        return Back(change, "Категорію правила змінено.");
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid ruleId, CancellationToken cancellationToken)
    {
        var change = await ruleService.DeleteAsync(User.GetUserId(), ruleId, cancellationToken);
        return Back(change, "Правило видалено.");
    }

    private RedirectToPageResult Back(RuleChange change, string successMessage)
    {
        if (change.Result.Succeeded)
        {
            TempData["Success"] = $"{successMessage} Оновлено операцій: {change.Recategorized}.";
        }
        else
        {
            TempData["Error"] = change.Result.Error;
        }
        return RedirectToPage();
    }
}
