namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// Timing of the background sync. Monobank allows one request per 60 seconds per token.
/// </summary>
public static class MonobankSchedule
{
    /// <summary>The gap between two requests with one token; a second more than Monobank's limit.</summary>
    public static readonly TimeSpan RequestInterval = TimeSpan.FromSeconds(61);

    /// <summary>The wait after Monobank answered 429 Too Many Requests.</summary>
    public static readonly TimeSpan RateLimitedDelay = TimeSpan.FromMinutes(2);

    /// <summary>The wait after a network error or an unexpected answer.</summary>
    public static readonly TimeSpan ErrorDelay = TimeSpan.FromMinutes(5);

    /// <summary>The longest wait of an account whose statement requests keep failing.</summary>
    public static readonly TimeSpan MaxAccountRetryDelay = TimeSpan.FromHours(6);

    /// <summary>
    /// The wait of an account after <paramref name="failedAttempts"/> failed requests in a row:
    /// <see cref="ErrorDelay"/>, doubled after each further failure, up to <see cref="MaxAccountRetryDelay"/>.
    /// </summary>
    public static TimeSpan AccountRetryDelay(int failedAttempts)
    {
        var delay = ErrorDelay;
        for (var i = 1; i < failedAttempts && delay < MaxAccountRetryDelay; i++)
        {
            delay *= 2;
        }
        return delay < MaxAccountRetryDelay ? delay : MaxAccountRetryDelay;
    }

    /// <summary>How often the list of accounts is read again.</summary>
    public static readonly TimeSpan ClientInfoInterval = TimeSpan.FromHours(24);

    /// <summary>The wait before a failed webhook registration is tried again.</summary>
    public static readonly TimeSpan WebhookRetryInterval = TimeSpan.FromHours(1);

    /// <summary>How often new operations are fetched while the webhook delivers them anyway.</summary>
    public static readonly TimeSpan WebhookPollInterval = TimeSpan.FromHours(6);

    /// <summary>
    /// How often the statement of an account with unsettled operations (holds) is read again from
    /// the oldest of them. A hold settles within days, often with another amount.
    /// </summary>
    public static readonly TimeSpan HoldRecheckInterval = TimeSpan.FromHours(3);

    /// <summary>Every forward window starts this much before the end of the previous one, for late operations.</summary>
    public static readonly TimeSpan ForwardOverlap = TimeSpan.FromHours(1);

    /// <summary>
    /// The longest a connection with nothing to do is left alone, so it still notices what changed
    /// without a wake-up (e.g. new settings after a restart).
    /// </summary>
    public static readonly TimeSpan MaxIdle = TimeSpan.FromHours(1);

    /// <summary>How often the worker looks for due work.</summary>
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(15);
}
