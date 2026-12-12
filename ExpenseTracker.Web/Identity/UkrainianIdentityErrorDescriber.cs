using Microsoft.AspNetCore.Identity;

namespace ExpenseTracker.Web.Identity;

/// <summary>
/// Ukrainian texts for the Identity errors this app can show.
/// </summary>
public sealed class UkrainianIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError DefaultError() =>
        Error(nameof(DefaultError), "Сталася невідома помилка.");

    public override IdentityError ConcurrencyFailure() =>
        Error(nameof(ConcurrencyFailure), "Дані щойно змінилися в іншому сеансі. Спробуйте ще раз.");

    public override IdentityError PasswordMismatch() =>
        Error(nameof(PasswordMismatch), "Невірний пароль.");

    public override IdentityError InvalidUserName(string? userName) =>
        Error(nameof(InvalidUserName), "Логін може містити лише латинські літери, цифри, підкреслення або дефіси.");

    public override IdentityError DuplicateUserName(string userName) =>
        Error(nameof(DuplicateUserName), "Цей логін уже зайнятий.");

    public override IdentityError PasswordTooShort(int length) =>
        Error(nameof(PasswordTooShort), $"Пароль має містити щонайменше {length} символів.");

    public override IdentityError PasswordRequiresDigit() =>
        Error(nameof(PasswordRequiresDigit), "Пароль має містити хоча б одну цифру.");

    public override IdentityError UserLockoutNotEnabled() =>
        Error(nameof(UserLockoutNotEnabled), "Блокування для цього користувача вимкнено.");

    private static IdentityError Error(string code, string description) => new() { Code = code, Description = description };
}
