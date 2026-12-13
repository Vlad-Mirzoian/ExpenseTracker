namespace ExpenseTracker.Data.Model;

public enum RuleMatch
{
    /// <summary>The whole description (Transaction.MerchantKey) equals the pattern.</summary>
    Equals = 0,

    /// <summary>The description or the counterparty (Transaction.SearchText) contains the pattern.</summary>
    Contains = 1,
}

/// <summary>
/// A user's rule that puts matching operations into a category, over the category of their MCC
/// code. A category chosen by hand for one operation wins over every rule.
/// </summary>
public class CategoryRule
{
    public const int TextMaxLength = 200;
    public const int MaxPerUser = 200;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public AppUser User { get; set; } = null!;

    public RuleMatch Match { get; set; }

    /// <summary>The text as the user entered it, for display.</summary>
    public required string Text { get; set; }

    /// <summary>The normalized text that is matched; unique per user and match.</summary>
    public required string Pattern { get; set; }

    public Guid CategoryId { get; set; }

    public Category Category { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; }
}
