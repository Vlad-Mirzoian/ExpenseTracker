namespace ExpenseTracker.Data.Model;

/// <summary>What the operations of a category mean for the totals.</summary>
public enum CategoryKind
{
    /// <summary>Purchases and services: money that comes back (a refund) lowers the spending.</summary>
    Spending = 0,

    /// <summary>Transfers and cash: money out is spent, money in is received.</summary>
    Transfer = 1,

    Income = 2,

    Other = 3,
}

/// <summary>
/// A category, shared by all users. The list and the MCC codes of each category are fixed in
/// <see cref="BuiltInCategories"/>; the table lets transactions, rules and groups reference them.
/// A user regroups operations with groups (<see cref="Group"/>) and moves them with rules
/// (<see cref="CategoryRule"/>), not by changing categories.
/// </summary>
public class Category
{
    public const int NameMaxLength = 50;

    public Guid Id { get; set; }

    public required string Name { get; set; }

    public CategoryKind Kind { get; set; }
}
