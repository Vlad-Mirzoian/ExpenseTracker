namespace ExpenseTracker.Data.Model;

public class Transaction
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public AppUser User { get; set; } = null!;

    /// <summary>
    /// The Monobank statement item id. Unique per user, so a repeated import adds nothing.
    /// </summary>
    public required string ExternalId { get; set; }

    public required string Description { get; set; }

    /// <summary>
    /// Signed amount in hryvnias: negative for expenses, positive for income.
    /// </summary>
    public decimal Amount { get; set; }

    public DateTimeOffset Date { get; set; }

    public int? MccCode { get; set; }

    /// <summary>
    /// The built-in category. Custom categories are derived from it through <see cref="CategoryRelationship"/>.
    /// </summary>
    public Guid CategoryId { get; set; }

    public Category Category { get; set; } = null!;

    /// <summary>
    /// The user chose the category by hand; automatic categorization must not change it.
    /// </summary>
    public bool IsManuallyCategorized { get; set; }

    public bool IsExpense => Amount < 0;
}
