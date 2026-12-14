using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services;
using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace ExpenseTracker.Web.Pages;

/// <summary>
/// Creates, changes and deletes groups from the dialogs of any page, then goes back to that page
/// (Post/Redirect/Get) with a message in TempData. There is nothing to show here.
/// </summary>
public sealed class GroupsModel(GroupService groupService, TransactionService transactionService) : PageModel
{
    public IActionResult OnGet() => RedirectToPage("/Index");

    /// <summary>For the dialogs, while the user chooses: how many operations the group would have.</summary>
    public async Task<IActionResult> OnGetPreviewAsync(List<Guid>? categoryIds, string? keywords, CancellationToken cancellationToken)
    {
        var (group, problem) = GroupService.Draft(categoryIds, keywords);
        var count = group is null ? (int?)null : await transactionService.CountAsync(User.GetUserId(), group, cancellationToken);
        return Partial("_MatchPreview", new MatchPreview(
            "До групи потрапить операцій за весь час", "Нові потраплять, щойно з’являться.", count, problem));
    }

    public async Task<IActionResult> OnPostCreateAsync(
        string? name, List<Guid>? categoryIds, string? keywords, string? returnUrl, CancellationToken cancellationToken)
    {
        var result = await groupService.CreateAsync(User.GetUserId(), name, categoryIds, keywords, cancellationToken);
        return Back(result, "Групу створено.", returnUrl);
    }

    public async Task<IActionResult> OnPostEditAsync(
        Guid editGroupId, string? name, List<Guid>? categoryIds, string? keywords, string? returnUrl, CancellationToken cancellationToken)
    {
        var result = await groupService.UpdateAsync(User.GetUserId(), editGroupId, name, categoryIds, keywords, cancellationToken);
        return Back(result, "Групу збережено.", returnUrl);
    }

    public async Task<IActionResult> OnPostDeleteAsync(Guid deleteGroupId, string? returnUrl, CancellationToken cancellationToken)
    {
        var result = await groupService.DeleteAsync(User.GetUserId(), deleteGroupId, cancellationToken);
        if (result.Succeeded && ShowsGroup(returnUrl, deleteGroupId))
        {
            // The page showed the group that is gone.
            returnUrl = null;
        }
        return Back(result, "Групу видалено.", returnUrl);
    }

    private IActionResult Back(OperationResult result, string successMessage, string? returnUrl)
    {
        if (result.Succeeded)
        {
            TempData["Success"] = successMessage;
        }
        else
        {
            TempData["Error"] = result.Error;
        }
        // Only a page of this app: a link from elsewhere must not send the user away after a post.
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToPage("/Index");
    }

    private static bool ShowsGroup(string? url, Guid groupId)
    {
        var start = url?.IndexOf('?') ?? -1;
        return start >= 0
               && QueryHelpers.ParseQuery(url![start..]).TryGetValue("groupId", out var values)
               && values.Any(v => Guid.TryParse(v, out var id) && id == groupId);
    }
}
