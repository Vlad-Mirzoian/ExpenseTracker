namespace ExpenseTracker.Web.Security;

public static class AntiforgerySetup
{
    /// <summary>
    /// The header that carries the antiforgery token of requests made by htmx; the layout sets it
    /// on &lt;body hx-headers&gt;. Forms keep sending the token as a hidden field.
    /// </summary>
    public const string HeaderName = "RequestVerificationToken";
}
