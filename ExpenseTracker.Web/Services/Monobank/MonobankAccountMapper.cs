using ExpenseTracker.Data.Model;

namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// Brings the stored accounts in line with client-info: adds new ones, refreshes titles and marks
/// the ones that are gone as inactive (their transactions stay).
/// </summary>
internal static class MonobankAccountMapper
{
    public static void Apply(MonobankConnection connection, MonobankClientInfo info, DateTimeOffset now)
    {
        if (info.ClientId is { Length: > 0 and <= MonobankConnection.ClientIdMaxLength } clientId)
        {
            connection.ClientId = clientId;
        }
        connection.ClientName = MonobankText.Truncate(info.Name, MonobankConnection.ClientNameMaxLength);
        connection.LastClientInfoAt = now;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var card in info.Accounts)
        {
            Upsert(connection, seen, card.Id, BankAccountKind.Card, card.CurrencyCode, CardTitle(card), MonobankText.Iban(card.Iban));
        }
        foreach (var jar in info.Jars)
        {
            Upsert(connection, seen, jar.Id, BankAccountKind.Jar, jar.CurrencyCode, JarTitle(jar), iban: null);
        }
        foreach (var account in connection.Accounts.Where(a => !seen.Contains(a.ExternalId)))
        {
            account.IsActive = false;
        }
    }

    private static void Upsert(
        MonobankConnection connection, HashSet<string> seen, string id, BankAccountKind kind, int currencyCode, string title,
        string? iban)
    {
        if (string.IsNullOrEmpty(id) || id.Length > BankAccount.ExternalIdMaxLength || !seen.Add(id))
        {
            return;
        }

        var account = connection.Accounts.FirstOrDefault(a => a.ExternalId == id);
        if (account is null)
        {
            connection.Accounts.Add(new BankAccount
            {
                Id = Guid.CreateVersion7(),
                ExternalId = id,
                Kind = kind,
                CurrencyCode = currencyCode,
                Title = title,
                Iban = iban,
                // A transfer to a jar is already an expense of the card, and other currencies
                // cannot be added to hryvnias: count only hryvnia cards by default.
                IncludeInStats = kind == BankAccountKind.Card && currencyCode == BankAccount.Hryvnia,
            });
            return;
        }

        account.Kind = kind;
        account.CurrencyCode = currencyCode;
        account.Title = title;
        account.Iban = iban;
        account.IsActive = true;
        account.IncludeInStats &= account.CanCountInStats;
    }

    private static string CardTitle(MonobankAccountInfo card)
    {
        var name = card.Type switch
        {
            "black" => "Чорна картка",
            "white" => "Біла картка",
            "platinum" => "Platinum",
            "iron" => "Iron",
            "yellow" => "Жовта картка",
            "fop" => "Рахунок ФОП",
            "eAid" => "єПідтримка",
            "madeInUkraine" => "Made in Ukraine",
            _ => "Картка",
        };
        var number = card.MaskedPan.FirstOrDefault() ?? card.Iban;
        var suffix = number is { Length: >= 4 } ? " ··" + number[^4..] : string.Empty;
        return MonobankText.Truncate(name + suffix + CurrencySuffix(card.CurrencyCode), BankAccount.TitleMaxLength)!;
    }

    private static string JarTitle(MonobankJarInfo jar)
    {
        var title = string.IsNullOrWhiteSpace(jar.Title) ? "Банка" : $"Банка «{jar.Title.Trim()}»";
        return MonobankText.Truncate(title + CurrencySuffix(jar.CurrencyCode), BankAccount.TitleMaxLength)!;
    }

    private static string CurrencySuffix(int currencyCode) =>
        currencyCode == BankAccount.Hryvnia ? string.Empty : $" ({CurrencyName(currencyCode)})";

    public static string CurrencyName(int currencyCode) => currencyCode switch
    {
        980 => "UAH",
        840 => "USD",
        978 => "EUR",
        985 => "PLN",
        826 => "GBP",
        _ => currencyCode.ToString(System.Globalization.CultureInfo.InvariantCulture),
    };
}
