using System.Text.Json;

namespace ExpenseTracker.Web;

public static class Htmx
{
    /// <summary>The request was made by htmx and expects a fragment of the page rather than all of it.</summary>
    public static bool IsHtmx(this HttpRequest request) =>
        request.Headers.TryGetValue("HX-Request", out var value) && value == "true"
        // A history restore asks for the whole page.
        && !request.Headers.ContainsKey("HX-History-Restore-Request");

    /// <summary>
    /// A short message that wwwroot/js/app.js shows at the bottom of the page once htmx has the
    /// answer. The JSON escapes all but ASCII, as a header needs.
    /// </summary>
    public static void Toast(this HttpResponse response, string message, bool isError = false) =>
        response.Headers["HX-Trigger"] = JsonSerializer.Serialize(new { toast = new { message, isError } });
}
