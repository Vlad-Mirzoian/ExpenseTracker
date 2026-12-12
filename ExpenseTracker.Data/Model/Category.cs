namespace ExpenseTracker.Data.Model;

/// <summary>
/// A built-in category (shared, matched by MCC code) or a user's custom category, which groups
/// one or more built-in categories.
/// </summary>
public class Category
{
    public const int NameMaxLength = 50;

    public Guid Id { get; set; }

    public required string Name { get; set; }

    /// <summary>
    /// MCC codes that put a transaction into this category. Only built-in categories have them.
    /// </summary>
    public int[] MccCodes { get; set; } = [];

    public bool IsBuiltIn { get; set; }

    /// <summary>
    /// The owner of a custom category; <c>null</c> for built-in categories.
    /// </summary>
    public Guid? UserId { get; set; }

    public AppUser? User { get; set; }

    /// <summary>
    /// For a custom category: links to the built-in categories it groups.
    /// </summary>
    public List<CategoryRelationship> BaseCategories { get; set; } = [];
}
