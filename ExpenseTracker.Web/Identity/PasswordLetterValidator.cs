using ExpenseTracker.Data.Model;
using Microsoft.AspNetCore.Identity;

namespace ExpenseTracker.Web.Identity;

/// <summary>
/// Requires at least one letter in a password; Identity has no such option of its own.
/// </summary>
public sealed class PasswordLetterValidator : IPasswordValidator<AppUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<AppUser> manager, AppUser user, string? password) =>
        Task.FromResult(password is not null && password.Any(char.IsLetter)
            ? IdentityResult.Success
            : IdentityResult.Failed(new IdentityError
            {
                Code = "PasswordRequiresLetter",
                Description = "Пароль має містити хоча б одну літеру.",
            }));
}
