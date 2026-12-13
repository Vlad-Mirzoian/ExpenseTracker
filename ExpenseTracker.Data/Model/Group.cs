namespace ExpenseTracker.Data.Model;

/// <summary>
/// A user's group of operations: those of the chosen categories and those whose description or
/// counterparty contains one of the keywords. Groups may overlap, so membership is never stored:
/// it is worked out when operations are read.
/// </summary>
public class Group
{
    public const int NameMaxLength = 50;
    public const int MaxPerUser = 50;
    public const int MaxKeywords = 20;
    public const int KeywordMinLength = 2;
    public const int KeywordMaxLength = 50;

    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public AppUser User { get; set; } = null!;

    public required string Name { get; set; }

    /// <summary>The name in lower case: names are unique per user regardless of case.</summary>
    public required string NameKey { get; set; }

    /// <summary>Normalized keywords (see Transaction.SearchText), matched as substrings.</summary>
    public string[] Keywords { get; set; } = [];

    public List<GroupCategory> Categories { get; set; } = [];
}

public class GroupCategory
{
    public Guid GroupId { get; set; }

    public Group Group { get; set; } = null!;

    public Guid CategoryId { get; set; }

    public Category Category { get; set; } = null!;
}
