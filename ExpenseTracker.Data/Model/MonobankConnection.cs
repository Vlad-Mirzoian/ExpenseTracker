namespace ExpenseTracker.Data.Model;

/// <summary>
/// The user's link to the Monobank personal API.
/// </summary>
public class MonobankConnection
{
    public Guid UserId { get; set; }

    public AppUser User { get; set; } = null!;

    /// <summary>
    /// The personal token, encrypted with ASP.NET Core Data Protection. Never shown to anyone.
    /// </summary>
    public required string ProtectedToken { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// When the statement was last requested, successfully or not. Monobank allows one request
    /// per 60 seconds per token and counts failed requests too.
    /// </summary>
    public DateTimeOffset? LastSyncAttemptAt { get; set; }
}
