using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseTracker.Web.Pages.Auth;

public sealed class RegisterModel(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    MonobankTokenProtector tokenProtector,
    TimeProvider time) : PageModel
{
    [BindProperty]
    public RegisterInput Input { get; set; } = new();

    public IActionResult OnGet() =>
        User.Identity?.IsAuthenticated == true ? RedirectToPage("/Index") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        if (!ModelState.IsValid)
        {
            return Page();
        }

        // The user and the Monobank connection are inserted by one SaveChanges call.
        var user = new AppUser
        {
            UserName = Input.UserName.Trim(),
            MonobankConnection = new MonobankConnection
            {
                ProtectedToken = tokenProtector.Protect(Input.MonobankToken.Trim()),
                CreatedAt = time.GetUtcNow(),
            },
        };
        var result = await userManager.CreateAsync(user, Input.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
            {
                var field = error.Code.Contains("UserName", StringComparison.Ordinal) ? "Input.UserName"
                    : error.Code.StartsWith("Password", StringComparison.Ordinal) ? "Input.Password"
                    : string.Empty;
                ModelState.AddModelError(field, error.Description);
            }
            return Page();
        }

        await signInManager.SignInAsync(user, isPersistent: false);
        return RedirectToPage("/Index");
    }

    public sealed class RegisterInput
    {
        [Display(Name = "Логін")]
        [Required(ErrorMessage = "Вкажіть логін.")]
        [StringLength(IdentitySetup.UserNameMaxLength, MinimumLength = IdentitySetup.UserNameMinLength,
            ErrorMessage = "Логін має бути від {2} до {1} символів.")]
        [RegularExpression(IdentitySetup.UserNamePattern,
            ErrorMessage = "Логін може містити лише латинські літери, цифри, підкреслення або дефіси.")]
        public string UserName { get; set; } = string.Empty;

        [Display(Name = "Пароль")]
        [Required(ErrorMessage = "Вкажіть пароль.")]
        [StringLength(IdentitySetup.PasswordMaxLength, MinimumLength = IdentitySetup.PasswordMinLength,
            ErrorMessage = "Пароль має бути від {2} до {1} символів.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Display(Name = "Повторіть пароль")]
        [Required(ErrorMessage = "Повторіть пароль.")]
        [Compare(nameof(Password), ErrorMessage = "Паролі не збігаються.")]
        [DataType(DataType.Password)]
        public string ConfirmPassword { get; set; } = string.Empty;

        [Display(Name = "Токен Monobank")]
        [Required(ErrorMessage = "Вкажіть токен Monobank.")]
        [StringLength(100, MinimumLength = 10, ErrorMessage = "Токен має бути від {2} до {1} символів.")]
        public string MonobankToken { get; set; } = string.Empty;
    }
}
