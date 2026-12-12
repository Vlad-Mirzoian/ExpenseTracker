using System.Security.Claims;

namespace ExpenseTracker.Web.Identity;

public static class ClaimsPrincipalExtensions
{
    /// <summary>
    /// The id of the signed-in user. Pages require authentication, so a missing id is a bug.
    /// </summary>
    public static Guid GetUserId(this ClaimsPrincipal principal) =>
        Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id)
            ? id
            : throw new InvalidOperationException("The user is not signed in.");
}
