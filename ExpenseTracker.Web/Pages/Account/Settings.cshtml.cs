using System.ComponentModel.DataAnnotations;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Identity;
using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Monobank;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseTracker.Web.Pages.Account;

/// <summary>
/// Monobank (connecting, counted accounts, token, disconnecting) and the account itself (login,
/// password, deletion). Login and password changes update the security stamp, which signs out the
/// user's other sessions; the current one is refreshed. Disconnecting and deleting ask for the password.
/// </summary>
public sealed class SettingsModel(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    MonobankConnectionService monobank,
    TransactionService transactions,
    GroupService groups,
    TimeProvider time) : PageModel
{
    public ChangeLoginInput ChangeLogin { get; set; } = new();

    public ChangePasswordInput ChangePassword { get; set; } = new();

    public ChangeTokenInput ChangeToken { get; set; } = new();

    public ConnectInput ConnectMonobank { get; set; } = new();

    public PasswordInput DisconnectMonobank { get; set; } = new();

    public PasswordInput DeleteAccount { get; set; } = new();

    public MonobankSettings? Monobank { get; private set; }

    public IActionResult OnGet() => Page();

    /// <summary>Loads the Monobank section whenever the page itself is shown.</summary>
    public override async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        var executed = await next();
        if (executed.Result is PageResult && executed.Exception is null)
        {
            Monobank = await monobank.GetSettingsAsync(User.GetUserId(), HttpContext.RequestAborted);
        }
    }

    /// <summary>
    /// Every operation of the user as a CSV file, also those the lists leave out: for keeping
    /// them before disconnecting Monobank or deleting the account.
    /// </summary>
    public async Task<IActionResult> OnGetExportAsync(CancellationToken cancellationToken)
    {
        var userId = User.GetUserId();
        await TransactionCsv.SendAsync(
            Response,
            $"operations-all-{Period.Iso(Kyiv.Today(time))}.csv",
            transactions.ExportAllAsync(userId),
            await groups.ListAsync(userId, cancellationToken),
            cancellationToken);
        return new EmptyResult();
    }

    public async Task<IActionResult> OnPostSaveAccountsAsync(List<Guid>? includedAccountIds, CancellationToken cancellationToken)
    {
        var result = await monobank.SetAccountsInStatsAsync(User.GetUserId(), includedAccountIds ?? [], cancellationToken);
        if (result.Succeeded)
        {
            TempData["Success"] = "Рахунки збережено.";
        }
        else
        {
            TempData["Error"] = result.Error;
        }
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostChangeTokenAsync(ChangeTokenInput changeToken, CancellationToken cancellationToken)
    {
        ChangeToken = changeToken;
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var result = await monobank.ReplaceTokenAsync(User.GetUserId(), changeToken.NewToken.Trim(), cancellationToken);
        if (!result.Succeeded)
        {
            ModelState.AddModelError("ChangeToken.NewToken", result.Error!);
            return Page();
        }

        TempData["Success"] = "Токен збережено. Синхронізацію з Monobank відновлено.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostConnectMonobankAsync(ConnectInput connectMonobank, CancellationToken cancellationToken)
    {
        ConnectMonobank = connectMonobank;
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var result = await monobank.ConnectAsync(User.GetUserId(), connectMonobank.Token.Trim(), cancellationToken);
        if (!result.Succeeded)
        {
            ModelState.AddModelError("ConnectMonobank.Token", result.Error!);
            return Page();
        }

        TempData["Success"] = "Monobank підключено. Операції завантажуються у фоні: спершу останній місяць, далі історія.";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostDisconnectMonobankAsync(PasswordInput disconnectMonobank, CancellationToken cancellationToken)
    {
        DisconnectMonobank = disconnectMonobank;
        if (!ModelState.IsValid)
        {
            return Page();
        }
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }
        if (!await CheckPasswordAsync(user, disconnectMonobank.Password, "DisconnectMonobank.Password"))
        {
            return Page();
        }

        var result = await monobank.DisconnectAsync(user.Id, cancellationToken);
        if (result.Succeeded)
        {
            TempData["Success"] = "Monobank відключено, його рахунки й операції видалено. Групи й правила залишилися.";
        }
        else
        {
            TempData["Error"] = result.Error;
        }
        return RedirectToPage();
    }

    /// <summary>Deletes the user; the database deletes the rest with them (see AppDbContext).</summary>
    public async Task<IActionResult> OnPostDeleteAccountAsync(PasswordInput deleteAccount)
    {
        DeleteAccount = deleteAccount;
        if (!ModelState.IsValid)
        {
            return Page();
        }
        var user = await userManager.GetUserAsync(User);
        if (user is null)
        {
            return Challenge();
        }
        if (!await CheckPasswordAsync(user, deleteAccount.Password, "DeleteAccount.Password"))
        {
            return Page();
        }

        var result = await userManager.DeleteAsync(user);
        if (!result.Succeeded)
        {
            AddErrors(result, "DeleteAccount.Password");
            return Page();
        }

        await signInManager.SignOutAsync();
        TempData["Success"] = "Обліковий запис і всі його дані видалено.";
        return RedirectToPage("/Auth/Login");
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

    public sealed class ChangeTokenInput
    {
        [Display(Name = "Новий токен Monobank")]
        [Required(ErrorMessage = "Вкажіть токен Monobank.")]
        [StringLength(100, MinimumLength = 10, ErrorMessage = "Токен має бути від {2} до {1} символів.")]
        public string NewToken { get; set; } = string.Empty;
    }

    public sealed class ConnectInput
    {
        [Display(Name = "Токен Monobank")]
        [Required(ErrorMessage = "Вкажіть токен Monobank.")]
        [StringLength(100, MinimumLength = 10, ErrorMessage = "Токен має бути від {2} до {1} символів.")]
        public string Token { get; set; } = string.Empty;
    }

    /// <summary>The password that confirms a step that deletes data.</summary>
    public sealed class PasswordInput
    {
        [Display(Name = "Пароль")]
        [Required(ErrorMessage = "Вкажіть пароль.")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;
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
