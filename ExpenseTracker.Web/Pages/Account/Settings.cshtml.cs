using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseTracker.Web.Pages.Account;

/// <summary>
/// Login and password change. Both update the security stamp, which signs out the user's other
/// sessions; the current one is refreshed.
/// </summary>
public sealed class SettingsModel(UserManager<AppUser> userManager, SignInManager<AppUser> signInManager) : PageModel
{
    public ChangeLoginInput ChangeLogin { get; set; } = new();

    public ChangePasswordInput ChangePassword { get; set; } = new();

    public void OnGet()
    {
    }

    public async Task<IActionResult> OnPostChangeLoginAsync(ChangeLoginInput changeLogin)
    {
        ChangeLogin = changeLogin;
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }
        if (!await CheckPasswordAsync(user, changeLogin.CurrentPassword, "ChangeLogin.CurrentPassword"))
        {
            return Page();
        }

        var result = await userManager.SetUserNameAsync(user, changeLogin.NewUserName.Trim());
        if (!result.Succeeded)
        {
            AddErrors(result, "ChangeLogin.NewUserName");
            return Page();
        }

        await signInManager.RefreshSignInAsync(user);
        TempData["Success"] = "Логін змінено.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostChangePasswordAsync(ChangePasswordInput changePassword)
    {
        ChangePassword = changePassword;
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }
        if (!await CheckPasswordAsync(user, changePassword.CurrentPassword, "ChangePassword.CurrentPassword"))
        {
            return Page();
        }

        var result = await userManager.ChangePasswordAsync(user, changePassword.CurrentPassword, changePassword.NewPassword);
        if (!result.Succeeded)
        {
            AddErrors(result, "ChangePassword.NewPassword");
            return Page();
        }

        await signInManager.RefreshSignInAsync(user);
        TempData["Success"] = "Пароль змінено.";
        return RedirectToPage();
    }

    /// <summary>
    /// Wrong passwords here count towards the lockout, as on the login page.
    /// </summary>
    private async Task<bool> CheckPasswordAsync(AppUser user, string password, string field)
    {
        var check = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (check.Succeeded)
        {
            return true;
        }
        ModelState.AddModelError(field, check.IsLockedOut
            ? $"Забагато невдалих спроб. Спробуйте через {IdentitySetup.LockoutDuration.TotalMinutes:0} хвилин."
            : "Невірний поточний пароль.");
        return false;
    }

    private void AddErrors(IdentityResult result, string field)
    {
        foreach (var error in result.Errors)
        {
            ModelState.AddModelError(field, error.Description);
        }
    }

    public sealed class ChangeLoginInput
    {
        [Display(Name = "Новий логін")]
        [Required(ErrorMessage = "Вкажіть новий логін.")]
        [StringLength(IdentitySetup.UserNameMaxLength, MinimumLength = IdentitySetup.UserNameMinLength,
            ErrorMessage = "Логін має бути від {2} до {1} символів.")]
        [RegularExpression(IdentitySetup.UserNamePattern,
            ErrorMessage = "Логін може містити лише латинські літери, цифри, підкреслення або дефіси.")]
        public string NewUserName { get; set; } = string.Empty;

        [Display(Name = "Поточний пароль")]
        [Required(ErrorMessage = "Вкажіть поточний пароль.")]
        [DataType(DataType.Password)]
        public string CurrentPassword { get; set; } = string.Empty;
    }

    public sealed class ChangePasswordInput
    {
        [Display(Name = "Поточний пароль")]
        [Required(ErrorMessage = "Вкажіть поточний пароль.")]
        [DataType(DataType.Password)]
        public string CurrentPassword { get; set; } = string.Empty;

        [Display(Name = "Новий пароль")]
        [Required(ErrorMessage = "Вкажіть новий пароль.")]
        [StringLength(IdentitySetup.PasswordMaxLength, MinimumLength = IdentitySetup.PasswordMinLength,
            ErrorMessage = "Пароль має бути від {2} до {1} символів.")]
        [DataType(DataType.Password)]
        public string NewPassword { get; set; } = string.Empty;

        [Display(Name = "Повторіть новий пароль")]
        [Required(ErrorMessage = "Повторіть новий пароль.")]
        [Compare(nameof(NewPassword), ErrorMessage = "Паролі не збігаються.")]
        [DataType(DataType.Password)]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
