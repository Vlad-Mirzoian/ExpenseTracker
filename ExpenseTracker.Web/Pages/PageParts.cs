using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.AspNetCore.Routing;

namespace ExpenseTracker.Web.Pages;

/// <summary>The parts of the app in the menu. A page names its own in <c>ViewData["Section"]</c> or in its <see cref="SidebarState"/>.</summary>
public enum Section
{
    Overview,
    Transactions,
    Rules,
    Settings,
}

/// <summary>What the sidebar lists and which item is selected. Its links keep the period.</summary>
public sealed record SidebarState(
    IReadOnlyList<GroupItem> Groups, Period Period, Section Section, Guid? CategoryId = null, Guid? GroupId = null)
{
    /// <summary>The menu links: a group or a category in view is the current item instead of «Операції».</summary>
    public NavState Nav => new(Section == Section.Transactions && (CategoryId is not null || GroupId is not null) ? null : Section, Period.RouteValues);
}

/// <param name="Current">The part of the app on screen, marked in the menu; none when a group or category is.</param>
/// <param name="Period">The period in view, which the overview and operations links keep.</param>
/// <summary>The operations a group or a rule would take before it is saved (see _MatchPreview).</summary>
/// <param name="Count"><c>null</c> while nothing is chosen yet or with a <paramref name="Problem"/>.</param>
public sealed record MatchPreview(string Label, string WhenNone, int? Count, string? Problem);

public sealed record NavState(Section? Current, IReadOnlyDictionary<string, string>? Period = null);

public static class RouteValues
{
    /// <summary>A copy of <paramref name="values"/> with <paramref name="extra"/> set; an empty value removes the key.</summary>
    public static Dictionary<string, string> With(this IReadOnlyDictionary<string, string> values, params (string Key, string? Value)[] extra)
    {
        var copy = new Dictionary<string, string>(values);
        foreach (var (key, value) in extra)
        {
            if (string.IsNullOrEmpty(value))
            {
                copy.Remove(key);
            }
            else
            {
                copy[key] = value;
            }
        }
        return copy;
    }

    /// <summary>For redirects.</summary>
    public static RouteValueDictionary ToRouteValueDictionary(this IReadOnlyDictionary<string, string> values)
    {
        var route = new RouteValueDictionary();
        foreach (var (key, value) in values)
        {
            route[key] = value;
        }
        return route;
    }
}

/// <summary>The colour of a chart: spending and income keep theirs on every chart.</summary>
public enum Tone
{
    Expense,
    Income,
}

/// <param name="Href">Where the row leads, e.g. the operations of the category.</param>
/// <param name="Note">A second line under the bar, e.g. the refunds.</param>
public sealed record RankedRow(string Name, decimal Amount, string? Href = null, string? Note = null);

/// <summary>
/// Rows ranked by amount, each with a bar. Bars are as long as the amount is against the largest
/// row, or with <paramref name="AgainstWhole"/> against <paramref name="Whole"/>, on a track,
/// for parts that may overlap (groups). The share of <paramref name="Whole"/> is written next to the amount.
/// </summary>
public sealed record RankedList(IReadOnlyList<RankedRow> Rows, Tone Tone, decimal Whole, bool AgainstWhole = false)
{
    /// <summary>The bar length in whole percent, for the <c>bar-w-*</c> classes (see Styles/app.css).</summary>
    public int BarPercent(RankedRow row)
    {
        var scale = AgainstWhole ? Whole : Rows.Max(r => r.Amount);
        if (row.Amount <= 0 || scale <= 0)
        {
            return 0;
        }
        // A nonzero amount always shows at least a sliver.
        return (int)Math.Clamp(Math.Round(row.Amount / scale * 100), 1, 100);
    }
}

/// <summary>Spending and income by month, as a column chart with a table.</summary>
/// <param name="Id">Unique on the page: the id of the chart's data.</param>
/// <param name="Urls">For each month, the page to open when it is clicked.</param>
public sealed record TrendChart(string Id, IReadOnlyList<MonthTotal> Months, IReadOnlyList<string> Urls)
{
    /// <summary>
    /// «Витрати й надходження», or only the one that is there: the chart then has no legend
    /// (wwwroot/js/charts.js leaves out an empty series), so the text names its series.
    /// </summary>
    public string Series =>
        (Months.Any(m => m.Totals.Expenses != 0), Months.Any(m => m.Totals.Income != 0)) switch
        {
            (true, false) => "Витрати",
            (false, true) => "Надходження",
            _ => "Витрати й надходження",
        };

    /// <summary>The data for wwwroot/js/charts.js.</summary>
    public object Data => new
    {
        // The year under the first month and under every January.
        labels = Months.Select((m, i) => i == 0 || m.Month.Month == 1
            ? new[] { Display.ShortMonthName(m.Month), m.Month.Year.ToString(System.Globalization.CultureInfo.InvariantCulture) }
            : [Display.ShortMonthName(m.Month)]),
        titles = Months.Select(m => Display.MonthName(m.Month)),
        expenses = Months.Select(m => m.Totals.Expenses),
        income = Months.Select(m => m.Totals.Income),
        urls = Urls,
    };
}
