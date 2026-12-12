namespace ExpenseTracker.Data.Model;

public enum BankAccountKind
{
    Card = 0,
    Jar = 1,
}

/// <summary>
/// A Monobank card account or jar of the user, with the progress of its statement sync.
/// </summary>
public class BankAccount
{
    public const int ExternalIdMaxLength = 64;
    public const int TitleMaxLength = 100;
    public const int LastErrorMaxLength = 500;

    /// <summary>An IBAN has at most 34 characters.</summary>
    public const int IbanMaxLength = 34;

    /// <summary>ISO 4217 numeric code of the hryvnia. Only hryvnia accounts can count in the statistics.</summary>
    public const int Hryvnia = 980;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public MonobankConnection Connection { get; set; } = null!;

    /// <summary>The Monobank account or jar id.</summary>
    public required string ExternalId { get; set; }

    public BankAccountKind Kind { get; set; }

    /// <summary>ISO 4217 numeric currency code.</summary>
    public int CurrencyCode { get; set; }

    public required string Title { get; set; }

    /// <summary>
    /// The IBAN of a card account (jars have none). A transfer between two counted accounts is
    /// recognized by it and left out of the statistics.
    /// </summary>
    public string? Iban { get; set; }

    /// <summary>
    /// Count this account in the statistics and keep its statement in sync. By default only
    /// hryvnia cards: a transfer to a jar is already an expense of the card.
    /// </summary>
    public bool IncludeInStats { get; set; }

    /// <summary>The account was in the last client-info; closed accounts are kept but not synced.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>The statement is complete up to this time (the newest end).</summary>
    public DateTimeOffset? SyncedUntil { get; set; }

    /// <summary>The statement is complete back to this time (the oldest end).</summary>
    public DateTimeOffset? BackfilledFrom { get; set; }

    /// <summary>The history is loaded as far back as configured.</summary>
    public bool BackfillDone { get; set; }

    /// <summary>
    /// A window that was cut short (Monobank returns at most 500 operations per request) and must
    /// be requested again.
    /// </summary>
    public DateTimeOffset? GapFrom { get; set; }

    public DateTimeOffset? GapTo { get; set; }

    /// <summary>
    /// When the statement was last read again from the oldest unsettled operation (hold), to
    /// update the ones the bank has settled since.
    /// </summary>
    public DateTimeOffset? HoldsCheckedAt { get; set; }

    /// <summary>
    /// Statement requests for this account that failed in a row. The account waits longer after
    /// each one, so it does not take the turns of the other accounts.
    /// </summary>
    public int FailedAttempts { get; set; }

    /// <summary>The account is not synced before this time, after a failed request.</summary>
    public DateTimeOffset? RetryAt { get; set; }

    /// <summary>What went wrong with the last request for this account, for the user.</summary>
    public string? LastError { get; set; }

    public bool CanCountInStats => CurrencyCode == Hryvnia;
}
