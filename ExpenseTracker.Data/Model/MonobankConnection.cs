namespace ExpenseTracker.Data.Model;

public enum MonobankConnectionStatus
{
    Active = 0,

    /// <summary>Monobank rejected the token (or it can no longer be decrypted); nothing is requested until it is replaced.</summary>
    InvalidToken = 1,
}

/// <summary>
/// The user's link to the Monobank personal API and the state of the background sync.
/// </summary>
public class MonobankConnection
{
    public const int ClientNameMaxLength = 200;
    public const int LastErrorMaxLength = 500;
    public const int ClientIdMaxLength = 64;

    public Guid UserId { get; set; }

    public AppUser User { get; set; } = null!;

    /// <summary>
    /// The personal token, encrypted with ASP.NET Core Data Protection. Never shown to anyone.
    /// </summary>
    public required string ProtectedToken { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public MonobankConnectionStatus Status { get; set; }

    /// <summary>
    /// Monobank's id of the client (from client-info). A Monobank account is connected to one
    /// user only: its tokens share one rate limit and one webhook.
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>The account holder's name from client-info.</summary>
    public string? ClientName { get; set; }

    /// <summary>
    /// The earliest time of the next request with this token. Monobank allows one request per
    /// 60 seconds per token and counts failed requests too.
    /// </summary>
    public DateTimeOffset NextRequestAt { get; set; }

    /// <summary>
    /// Nothing is due before this time: the background sync does not look at the connection until
    /// then. Set when a turn finds nothing to do; cleared by anything that makes new work (asking
    /// for an update, choosing accounts, a new token).
    /// </summary>
    public DateTimeOffset? IdleUntil { get; set; }

    /// <summary>When the list of accounts was last read (client-info).</summary>
    public DateTimeOffset? LastClientInfoAt { get; set; }

    /// <summary>The user asked to fetch new operations now («Оновити зараз»).</summary>
    public DateTimeOffset? RefreshRequestedAt { get; set; }

    /// <summary>What went wrong with the last request, for the user; cleared by a successful one.</summary>
    public string? LastError { get; set; }

    /// <summary>SHA-256 (hex) of the secret in this user's webhook URL.</summary>
    public string? WebhookSecretHash { get; set; }

    /// <summary>The public base URL the webhook was registered for; <c>null</c> while it is not registered.</summary>
    public string? WebhookBaseUrl { get; set; }

    /// <summary>The last attempt to register the webhook; a failed one is retried an hour later.</summary>
    public DateTimeOffset? WebhookAttemptAt { get; set; }

    public List<BankAccount> Accounts { get; set; } = [];
}
