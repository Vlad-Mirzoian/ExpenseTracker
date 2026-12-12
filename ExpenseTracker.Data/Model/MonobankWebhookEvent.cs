namespace ExpenseTracker.Data.Model;

/// <summary>
/// A webhook call from Monobank, stored as received and processed by the background sync, so
/// that the endpoint answers within Monobank's 5 seconds.
/// </summary>
public class MonobankWebhookEvent
{
    public const int ErrorMaxLength = 500;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public MonobankConnection Connection { get; set; } = null!;

    /// <summary>The request body (JSON).</summary>
    public required string Payload { get; set; }

    public DateTimeOffset ReceivedAt { get; set; }

    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>Why the event was skipped or failed, if it was.</summary>
    public string? Error { get; set; }
}
