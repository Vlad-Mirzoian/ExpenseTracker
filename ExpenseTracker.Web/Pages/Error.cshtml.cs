using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseTracker.Web.Pages;

[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
[IgnoreAntiforgeryToken]
public sealed class ErrorModel : PageModel
{
    public string Title { get; private set; } = "Помилка";

    public string Message { get; private set; } = "Під час обробки запиту сталася помилка. Спробуйте ще раз.";

    public string? RequestId { get; private set; }

    public void OnGet(int? statusCode) => Describe(statusCode);

    // The exception handler re-executes the original request, which may be a POST.
    public void OnPost(int? statusCode) => Describe(statusCode);

    private void Describe(int? statusCode)
    {
        if (statusCode == StatusCodes.Status404NotFound)
        {
            Title = "Не знайдено";
            Message = "Такої сторінки немає або вона вам недоступна.";
            return;
        }
        if (statusCode == StatusCodes.Status429TooManyRequests)
        {
            Title = "Забагато спроб";
            Message = int.TryParse(Response.Headers.RetryAfter, out var seconds) && seconds > 0
                ? $"Спробуйте знову через {Math.Max(1, (int)Math.Ceiling(seconds / 60.0))} хв."
                : "Зачекайте кілька хвилин і спробуйте знову.";
            return;
        }
        RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
    }
}
