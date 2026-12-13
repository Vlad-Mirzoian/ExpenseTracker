using System.Globalization;

namespace ExpenseTracker.Web;

/// <summary>
/// The days a page counts, in Kyiv time: a calendar month, a preset such as «3 місяці», or the
/// user's own dates. Pages take it from the query: <c>period</c> (a preset, a month such as
/// <c>2026-11</c>, or <c>custom</c>) and, for custom dates, <c>from</c> and <c>to</c>.
/// </summary>
public sealed record Period
{
    public const string ThisMonth = "this-month";
    public const string LastMonth = "last-month";
    public const string ThreeMonths = "3m";
    public const string TwelveMonths = "12m";
    public const string ThisYear = "year";
    public const string AllTime = "all";
    public const string Custom = "custom";

    /// <summary>The presets in the order pages offer them.</summary>
    public static IReadOnlyList<(string Key, string Name)> Presets { get; } =
    [
        (ThisMonth, "Цей місяць"),
        (LastMonth, "Минулий місяць"),
        (ThreeMonths, "3 місяці"),
        (TwelveMonths, "12 місяців"),
        (ThisYear, "Цей рік"),
        (AllTime, "Увесь час"),
    ];

    // Dates outside are ignored: no bank history goes back further, and date arithmetic stays safe.
    private static readonly DateOnly MinDate = new(2000, 1, 1);
    private static readonly DateOnly MaxDate = new(2099, 12, 31);

    /// <param name="shiftMonths">See <see cref="ShiftMonths"/>.</param>
    private Period(string key, DateOnly? from, DateOnly to, int? shiftMonths)
    {
        Key = key;
        From = from;
        To = to;
        ShiftMonths = shiftMonths;
    }

    /// <summary>The value of the <c>period</c> query parameter that selects this period.</summary>
    public string Key { get; }

    /// <summary>The first day; <c>null</c> to count from the oldest operation.</summary>
    public DateOnly? From { get; }

    /// <summary>The last day, counted in full.</summary>
    public DateOnly To { get; }

    /// <summary>The instant the period starts; <c>null</c> without a first day.</summary>
    public DateTimeOffset? Start => From is { } from ? Kyiv.StartOf(from) : null;

    /// <summary>The instant right after the period: the start of the day after <see cref="To"/>.</summary>
    public DateTimeOffset End => Kyiv.StartOf(To.AddDays(1));

    /// <summary>The first day of the month, when the period is one calendar month (or its days so far).</summary>
    public DateOnly? Month => ShiftMonths == 1 ? From : null;

    /// <summary>
    /// For periods made of whole months: how far back the comparable period lies, e.g. a year for
    /// «Цей рік». <c>null</c> for the user's own dates: the comparable period is the days right before.
    /// </summary>
    private int? ShiftMonths { get; }

    /// <summary>
    /// The period a page asks for. An unknown <paramref name="key"/> gives the preset
    /// <paramref name="defaultKey"/>; dates without a key give custom dates.
    /// </summary>
    public static Period Parse(string? key, DateOnly? from, DateOnly? to, DateOnly today, string defaultKey)
    {
        key = key?.Trim().ToLowerInvariant();
        if (key == Custom || (string.IsNullOrEmpty(key) && (from is not null || to is not null)))
        {
            return Between(from, to, today);
        }
        return Preset(key, today) ?? Preset(defaultKey, today) ?? ForMonth(today.Year, today.Month, today);
    }

    /// <summary>
    /// One calendar month; the current month ends today, so that it compares with the same days of
    /// the month before.
    /// </summary>
    public static Period ForMonth(int year, int month, DateOnly today)
    {
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var key = first == thisMonth ? ThisMonth
            : first == thisMonth.AddMonths(-1) ? LastMonth
            : first.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        return new Period(key, first, first <= today && today < last ? today : last, 1);
    }

    /// <summary>The user's own dates. Without a first day it counts from the oldest operation, without a last one up to today.</summary>
    public static Period Between(DateOnly? from, DateOnly? to, DateOnly today)
    {
        from = from is { } f && f >= MinDate && f <= MaxDate ? f : null;
        var last = to is { } t && t >= MinDate && t <= MaxDate ? t : today;
        if (from is { } first && first > last)
        {
            (from, last) = (last, first);
        }
        return new Period(Custom, from, last, null);
    }

    /// <summary>
    /// The period to compare with: the same days a month, a quarter or a year before, or for the
    /// user's own dates as many days right before. <c>null</c> when the period has no first day.
    /// </summary>
    public Period? Previous()
    {
        if (From is not { } from)
        {
            return null;
        }
        if (ShiftMonths is { } months)
        {
            // A period up to the end of a month compares with whole months: November with all of October.
            var to = To == EndOfMonth(To) ? EndOfMonth(To.AddMonths(-months)) : To.AddMonths(-months);
            return new Period(Custom, from.AddMonths(-months), to, months);
        }
        var days = To.DayNumber - from.DayNumber + 1;
        return new Period(Custom, from.AddDays(-days), from.AddDays(-1), null);
    }

    /// <summary>The month <paramref name="months"/> away from a one-month period; <c>null</c> for other periods.</summary>
    public Period? MonthAway(int months, DateOnly today) =>
        Month is { } month && month.AddMonths(months) is var other && other >= MinDate && other <= MaxDate
            ? ForMonth(other.Year, other.Month, today)
            : null;

    /// <summary>Query parameters that select this period again.</summary>
    public IReadOnlyDictionary<string, string> RouteValues
    {
        get
        {
            var values = new Dictionary<string, string> { ["period"] = Key };
            if (Key == Custom)
            {
                if (From is { } from)
                {
                    values["from"] = Iso(from);
                }
                values["to"] = Iso(To);
            }
            return values;
        }
    }

    public static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static Period? Preset(string? key, DateOnly today)
    {
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        switch (key)
        {
            case ThisMonth:
                return ForMonth(today.Year, today.Month, today);
            case LastMonth:
                var last = thisMonth.AddMonths(-1);
                return ForMonth(last.Year, last.Month, today);
            case ThreeMonths:
                return new Period(ThreeMonths, thisMonth.AddMonths(-2), today, 3);
            case TwelveMonths:
                return new Period(TwelveMonths, thisMonth.AddMonths(-11), today, 12);
            case ThisYear:
                return new Period(ThisYear, new DateOnly(today.Year, 1, 1), today, 12);
            case AllTime:
                return new Period(AllTime, null, today, null);
        }
        return DateOnly.TryParseExact(key, "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)
               && month >= MinDate && month <= MaxDate
            ? ForMonth(month.Year, month.Month, today)
            : null;
    }

    private static DateOnly EndOfMonth(DateOnly day) => new DateOnly(day.Year, day.Month, 1).AddMonths(1).AddDays(-1);
}
