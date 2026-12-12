namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// One operation of a Monobank statement. Amounts are in minor units (kopiyky) of the account currency.
/// </summary>
public sealed class MonobankStatementItem
{
    public required string Id { get; init; }

    /// <summary>Unix time, seconds.</summary>
    public long Time { get; init; }

    public string? Description { get; init; }

    public int Mcc { get; init; }

    public int OriginalMcc { get; init; }

    /// <summary>The amount is blocked but not yet settled.</summary>
    public bool Hold { get; init; }

    public long Amount { get; init; }

    public long OperationAmount { get; init; }

    /// <summary>ISO 4217 numeric code of the operation currency.</summary>
    public int CurrencyCode { get; init; }

    public long CommissionRate { get; init; }

    public long CashbackAmount { get; init; }

    public long Balance { get; init; }

    public string? Comment { get; init; }

    public string? ReceiptId { get; init; }

    public string? InvoiceId { get; init; }

    public string? CounterEdrpou { get; init; }

    public string? CounterIban { get; init; }

    public string? CounterName { get; init; }
}
