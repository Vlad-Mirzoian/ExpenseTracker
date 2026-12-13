namespace ExpenseTracker.Web;

public static class Htmx
{
    /// <summary>The request was made by htmx and expects a fragment of the page rather than all of it.</summary>
    public static bool IsHtmx(this HttpRequest request) =>
        request.Headers.TryGetValue("HX-Request", out var value) && value == "true"
        // A history restore asks for the whole page.
        && !request.Headers.ContainsKey("HX-History-Restore-Request");
}
