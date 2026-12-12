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
        RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
    }
}
