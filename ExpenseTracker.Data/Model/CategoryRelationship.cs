namespace ExpenseTracker.Data.Model;

/// <summary>
/// Puts a built-in category into a user's custom category. A transaction belongs to a custom
/// category when its built-in category is linked to it, so membership is never stored per transaction.
/// </summary>
public class CategoryRelationship
{
    public Guid CustomCategoryId { get; set; }

    public Category CustomCategory { get; set; } = null!;

    public Guid BaseCategoryId { get; set; }

    public Category BaseCategory { get; set; } = null!;
}
