using System.Globalization;

namespace ExpenseTracker.Web;

/// <summary>
/// Formatting used by the pages. Numbers follow the request culture (uk-UA); times are shown in Kyiv time.
/// </summary>
public static class Display
{
    // Written out rather than taken from the culture: the same text with or without ICU data.
    private static readonly string[] MonthNames =
        ["січень", "лютий", "березень", "квітень", "травень", "червень", "липень", "серпень", "вересень", "жовтень", "листопад", "грудень"];

    private static readonly string[] MonthNamesOf =
        ["січня", "лютого", "березня", "квітня", "травня", "червня", "липня", "серпня", "вересня", "жовтня", "листопада", "грудня"];

    private static readonly string[] ShortMonthNames =
        ["січ", "лют", "бер", "кві", "тра", "чер", "лип", "сер", "вер", "жов", "лис", "гру"];

    public static string Money(decimal amount) => amount.ToString("N2", CultureInfo.CurrentCulture) + " грн";

    /// <summary>Money with a sign also when positive: a change rather than an amount.</summary>
    public static string MoneyChange(decimal amount) => (amount > 0 ? "+" : amount < 0 ? "−" : "") + Money(Math.Abs(amount));

    /// <summary>A share of a whole, rounded to whole percent: «34%», or «&lt;1%» for a small nonzero part.</summary>
    public static string Share(decimal part, decimal whole)
    {
        if (whole <= 0 || part <= 0)
        {
            return "";
        }
        var percent = part / whole * 100;
        return percent < 1 ? "<1%" : Math.Round(percent).ToString("F0", CultureInfo.CurrentCulture) + "%";
    }

    /// <summary>«Грудень 2026».</summary>
    public static string MonthName(DateOnly month) => Capitalize(MonthNames[month.Month - 1]) + " " + month.Year;

    /// <summary>«грудня 2026», as in «до грудня 2026».</summary>
    public static string MonthNameOf(DateOnly month) => MonthNamesOf[month.Month - 1] + " " + month.Year;

    /// <summary>«гру», for chart axes.</summary>
    public static string ShortMonthName(DateOnly month) => ShortMonthNames[month.Month - 1];

    /// <summary>The title of a period: the month for one calendar month, otherwise its dates.</summary>
    public static string PeriodTitle(Period period) => period switch
    {
        { Key: Period.AllTime } => "Увесь час",
        { Month: { } month } => MonthName(month),
        _ => Range(period.From, period.To),
    };

    /// <summary>
    /// Dates in words, as short as they stay clear: «13 грудня 2026», «1–13 грудня 2026»,
    /// «1 жовтня – 13 грудня 2026», «1 січня 2025 – 13 грудня 2026», «2025 рік», «до 13 грудня 2026».
    /// </summary>
    public static string Range(DateOnly? from, DateOnly to)
    {
        if (from is not { } first)
        {
            return "до " + Day(to);
        }
        if (first == to)
        {
            return Day(to);
        }
        if (first == new DateOnly(first.Year, 1, 1) && to == new DateOnly(first.Year, 12, 31))
        {
            return first.Year + " рік";
        }
        if (first.Year == to.Year && first.Month == to.Month)
        {
            return $"{first.Day}–{Day(to)}";
        }
        return first.Year == to.Year
            ? $"{first.Day} {MonthNamesOf[first.Month - 1]} – {Day(to)}"
            : $"{Day(first)} – {Day(to)}";
    }

    /// <summary>«13 грудня 2026».</summary>
    public static string Day(DateOnly day) => $"{day.Day} {MonthNamesOf[day.Month - 1]} {day.Year}";

    public static string Percent(double value) => value.ToString("F1", CultureInfo.CurrentCulture) + "%";

    public static string Date(DateTimeOffset value) =>
        Kyiv.ToLocal(value).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset value) =>
        Kyiv.ToLocal(value).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string DateTime(DateTimeOffset value) =>
        Kyiv.ToLocal(value).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    private static string Capitalize(string text) => char.ToUpperInvariant(text[0]) + text[1..];
}
