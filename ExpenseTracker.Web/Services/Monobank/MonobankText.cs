namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// Makes text from Monobank safe to store: PostgreSQL rejects the NUL character, and Npgsql
/// rejects half of a surrogate pair (a cut emoji), so either would fail the whole save.
/// </summary>
internal static class MonobankText
{
    /// <summary>The text without NUL characters; <c>null</c> stays <c>null</c>.</summary>
    public static string? Clean(string? value) =>
        value is null || !value.Contains('\0') ? value : value.Replace("\0", string.Empty, StringComparison.Ordinal);

    /// <summary>An IBAN without spaces, or <c>null</c> when there is none or it is too long to be one.</summary>
    public static string? Iban(string? value)
    {
        var iban = Clean(value)?.Replace(" ", string.Empty, StringComparison.Ordinal);
        return string.IsNullOrEmpty(iban) || iban.Length > Data.Model.BankAccount.IbanMaxLength ? null : iban;
    }

    /// <summary>
    /// The cleaned text cut to <paramref name="maxLength"/> characters, never in the middle of a
    /// surrogate pair; <c>null</c> for <c>null</c>.
    /// </summary>
    public static string? Truncate(string? value, int maxLength)
    {
        value = Clean(value);
        if (value is null || value.Length <= maxLength)
        {
            return value;
        }
        var length = char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength;
        return value[..length];
    }
}
