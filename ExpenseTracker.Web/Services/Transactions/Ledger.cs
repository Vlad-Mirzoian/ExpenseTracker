using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;

namespace ExpenseTracker.Web.Services.Transactions;

/// <param name="Refunds">Money back in spending categories, already taken off <paramref name="Expenses"/>.</param>
public readonly record struct Totals(decimal Expenses, decimal Income, decimal Refunds = 0)
{
    public decimal Balance => Income - Expenses;

    public static Totals operator +(Totals left, Totals right) =>
        new(left.Expenses + right.Expenses, left.Income + right.Income, left.Refunds + right.Refunds);

    public static Totals Sum(IEnumerable<Totals> totals) => totals.Aggregate(default(Totals), (sum, item) => sum + item);
}

/// <summary>
/// How operations count in the totals, by the kind of their category:
/// <list type="bullet">
/// <item>spending: money back (a refund) lowers the spending of its category and is not income;</item>
/// <item>income: income, whatever the sign;</item>
/// <item>transfers and the rest: money out is spent, money in is received.</item>
/// </list>
/// </summary>
public static class Ledger
{
    public static readonly Guid[] SpendingCategoryIds = Ids(CategoryKind.Spending);

    public static readonly Guid[] IncomeCategoryIds = Ids(CategoryKind.Income);

    /// <summary>The totals of the operations of one category with one sign, summed up to <paramref name="sum"/>.</summary>
    public static Totals Count(Guid categoryId, bool moneyIn, decimal sum) =>
        (BuiltInCategories.Find(categoryId)?.Kind ?? CategoryKind.Other) switch
        {
            CategoryKind.Spending => new Totals(-sum, 0, moneyIn ? sum : 0),
            CategoryKind.Income => new Totals(0, sum),
            _ => moneyIn ? new Totals(0, sum) : new Totals(-sum, 0),
        };

    private static Guid[] Ids(CategoryKind kind) =>
        BuiltInCategories.All.Where(c => c.Kind == kind).Select(c => c.Id).ToArray();
}
