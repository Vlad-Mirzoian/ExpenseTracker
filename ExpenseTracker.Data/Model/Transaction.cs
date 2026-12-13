namespace ExpenseTracker.Data.Model;

public class Transaction
{
    public const int ExternalIdMaxLength = 64;
    public const int CommentMaxLength = 500;
    public const int CounterNameMaxLength = 200;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public AppUser User { get; set; } = null!;

    public Guid AccountId { get; set; }

    public BankAccount Account { get; set; } = null!;

    /// <summary>
    /// The Monobank statement item id. Unique per account, so a repeated import adds nothing.
    /// </summary>
    public required string ExternalId { get; set; }

    public required string Description { get; set; }

    /// <summary>
    /// Signed amount in the account currency: negative for expenses, positive for income.
    /// </summary>
    public decimal Amount { get; set; }

    /// <summary>Signed amount in the currency of the operation (e.g. dollars for a purchase abroad).</summary>
    public decimal OperationAmount { get; set; }

    /// <summary>ISO 4217 numeric code of the operation currency.</summary>
    public int OperationCurrencyCode { get; set; }

    public decimal CashbackAmount { get; set; }

    /// <summary>The account balance after the operation.</summary>
    public decimal Balance { get; set; }

    /// <summary>The amount is blocked but not settled yet; Monobank may still change it.</summary>
    public bool Hold { get; set; }

    public DateTimeOffset Date { get; set; }

    public int? MccCode { get; set; }

    /// <summary>The comment the sender wrote to a transfer.</summary>
    public string? Comment { get; set; }

    /// <summary>The other side of a transfer or payment by IBAN.</summary>
    public string? CounterName { get; set; }

    /// <summary>The IBAN of the other side of a transfer, when Monobank gives it.</summary>
    public string? CounterIban { get; set; }

    /// <summary>
    /// The normalized description: operations of one merchant share it. Rules «equals» match it.
    /// </summary>
    public string MerchantKey { get; set; } = string.Empty;

    /// <summary>
    /// The normalized description and counterparty. Rules «contains» and group keywords match it.
    /// </summary>
    public string SearchText { get; set; } = string.Empty;

    public Guid CategoryId { get; set; }

    public Category Category { get; set; } = null!;

    /// <summary>The user chose the category by hand; rules and MCC codes must not change it.</summary>
    public bool IsManuallyCategorized { get; set; }

    /// <summary>The rule that chose the category; <c>null</c> when it comes from the MCC code or by hand.</summary>
    public Guid? CategoryRuleId { get; set; }

    public CategoryRule? CategoryRule { get; set; }

    public bool IsExpense => Amount < 0;
}
