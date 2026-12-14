namespace ExpenseTracker.Web.Identity;

/// <summary>The <c>Registration</c> configuration section.</summary>
public sealed class RegistrationOptions
{
    public const string SectionName = "Registration";

    public const string ClosedMessage = "Реєстрацію на цьому сервері вимкнено. Обліковий запис може створити його власник.";

    /// <summary>
    /// New accounts can be created. Off for a server meant for its owner only, once the owner has
    /// signed up (README, «Розгортання»).
    /// </summary>
    public bool Enabled { get; set; } = true;
}
