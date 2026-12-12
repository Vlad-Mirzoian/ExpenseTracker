namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// The answer of <c>GET /personal/client-info</c>. Amounts are in minor units. A list that comes
/// as JSON <c>null</c> is read as empty.
/// </summary>
public sealed class MonobankClientInfo
{
    public string? ClientId { get; init; }

    public string? Name { get; init; }

    /// <summary>The webhook URL set for this token; empty when there is none.</summary>
    public string? WebHookUrl { get; init; }

    public List<MonobankAccountInfo> Accounts { get; init => field = value ?? []; } = [];

    public List<MonobankJarInfo> Jars { get; init => field = value ?? []; } = [];
}

public sealed class MonobankAccountInfo
{
    public required string Id { get; init; }

    /// <summary>black, white, platinum, iron, fop, yellow, eAid, …</summary>
    public string? Type { get; init; }

    public int CurrencyCode { get; init; }

    public List<string> MaskedPan { get; init => field = value ?? []; } = [];

    public string? Iban { get; init; }
}

public sealed class MonobankJarInfo
{
    public required string Id { get; init; }

    public string? Title { get; init; }

    public int CurrencyCode { get; init; }
}

/// <summary>
/// A webhook call: <c>{type:"StatementItem", data:{account:"...", statementItem:{...}}}</c>.
/// </summary>
public sealed class MonobankWebhookPayload
{
    public const string StatementItemType = "StatementItem";

    public string? Type { get; init; }

    public MonobankWebhookData? Data { get; init; }
}

public sealed class MonobankWebhookData
{
    public string? Account { get; init; }

    public MonobankStatementItem? StatementItem { get; init; }
}
