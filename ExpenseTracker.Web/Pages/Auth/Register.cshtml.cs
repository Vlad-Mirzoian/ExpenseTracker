using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services.Categorization;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.Web.Pages.Auth;

public sealed class RegisterModel(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    MonobankConnectionService monobank,
    IOptions<RegistrationOptions> registration) : PageModel
{
    [BindProperty]
    public RegisterInput Input { get; set; } = new();

    public bool Open => registration.Value.Enabled;

    public IActionResult OnGet() =>
        User.Identity?.IsAuthenticated == true ? RedirectToPage("/Index") : Page();

    public async Task<IActionResult> OnPostAsync(CancellationToken cancellationToken)
    {
        if (!Open)
        {
            Response.StatusCode = StatusCodes.Status403Forbidden;
            return Page();
        }
        if (!ModelState.IsValid)
        {
            return Page();
        }

        // Monobank allows one request per minute per token, so everything that can be checked
        // here is checked before the token is.
        // A new user has no operations yet: nothing to categorize again.
        var user = new AppUser { UserName = Input.UserName.Trim(), CategorizedVersion = Categorizer.Version };
        if (await userManager.FindByNameAsync(user.UserName) is not null)
        {
            ModelState.AddModelError("Input.UserName", userManager.ErrorDescriber.DuplicateUserName(user.UserName).Description);
        }
        foreach (var validator in userManager.PasswordValidators)
        {
            var passwordCheck = await validator.ValidateAsync(userManager, user, Input.Password);
            foreach (var error in passwordCheck.Errors)
            {
                ModelState.AddModelError("Input.Password", error.Description);
            }
        }
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var token = Input.MonobankToken?.Trim();
        if (!string.IsNullOrEmpty(token))
        {
            var tokenCheck = await monobank.CheckTokenAsync(token, cancellationToken: cancellationToken);
            if (tokenCheck.ClientInfo is not { } clientInfo)
            {
                ModelState.AddModelError("Input.MonobankToken", tokenCheck.Error!);
                return Page();
            }

            // The user, the connection and its accounts are inserted by one SaveChanges call.
            user.MonobankConnection = monobank.CreateConnection(token, clientInfo);
        }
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

        /// <summary>Can wait: Monobank can be connected later in the settings.</summary>
        [Display(Name = "Токен Monobank")]
        [StringLength(100, MinimumLength = 10, ErrorMessage = "Токен має бути від {2} до {1} символів.")]
        public string? MonobankToken { get; set; }
    }
}
