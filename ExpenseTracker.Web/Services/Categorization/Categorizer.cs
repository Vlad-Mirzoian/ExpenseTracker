using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;

namespace ExpenseTracker.Web.Services.Categorization;

/// <param name="Pattern">Normalized with <see cref="MerchantText.Normalize"/>.</param>
public sealed record RuleDefinition(Guid Id, RuleMatch Match, string Pattern, Guid CategoryId, DateTimeOffset CreatedAt);

/// <param name="RuleId">The rule that chose the category; <c>null</c> when the MCC code did.</param>
public readonly record struct Categorization(Guid CategoryId, Guid? RuleId);

/// <summary>
/// The only place that decides the category of an operation that was not categorized by hand:
/// <list type="number">
/// <item>a rule «equals» whose pattern is the whole description;</item>
/// <item>a rule «contains» found in the description or the counterparty: the longest pattern
/// first, as the more specific one, then the older rule;</item>
/// <item>the category of the MCC code; money that comes in with a transfer MCC code, or with one
/// no category has, is «Надходження», while money that comes back from a shop is a refund and
/// stays in the shop's category.</item>
/// </list>
/// </summary>
public sealed class Categorizer
{
    /// <summary>
    /// Raise it whenever a change here, in <see cref="MerchantText"/> or in the MCC codes of
    /// <see cref="BuiltInCategories"/> would categorize saved operations differently: the background
    /// worker then categorizes the operations of every user again.
    /// </summary>
    public const int Version = 1;

    private readonly Dictionary<string, RuleDefinition> equalsRules;
    private readonly RuleDefinition[] containsRules;

    public Categorizer(IEnumerable<RuleDefinition> rules)
    {
        var list = rules.ToList();
        equalsRules = list
            .Where(r => r.Match == RuleMatch.Equals && r.Pattern.Length > 0)
            .OrderBy(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .DistinctBy(r => r.Pattern, StringComparer.Ordinal)
            .ToDictionary(r => r.Pattern, StringComparer.Ordinal);
        containsRules = list
            .Where(r => r.Match == RuleMatch.Contains && r.Pattern.Length > 0)
            .OrderByDescending(r => r.Pattern.Length)
            .ThenBy(r => r.CreatedAt)
            .ThenBy(r => r.Id)
            .ToArray();
    }

    public static Categorizer WithoutRules { get; } = new([]);

    public Categorization Categorize(string merchantKey, string searchText, int? mcc, decimal amount)
    {
        if (merchantKey.Length > 0 && equalsRules.TryGetValue(merchantKey, out var equalsRule))
        {
            return new Categorization(equalsRule.CategoryId, equalsRule.Id);
        }
        foreach (var rule in containsRules)
        {
            if (searchText.Contains(rule.Pattern, StringComparison.Ordinal))
            {
                return new Categorization(rule.CategoryId, rule.Id);
            }
        }

        var category = BuiltInCategories.ForMcc(mcc);
        return amount > 0 && category.Kind is CategoryKind.Transfer or CategoryKind.Other
            ? new Categorization(BuiltInCategories.Income, null)
            : new Categorization(category.Id, null);
    }
}
