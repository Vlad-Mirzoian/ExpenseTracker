namespace ExpenseTracker.Web;

/// <summary>
/// Kyiv time: dates and times are shown in it, and days and months are counted in it.
/// </summary>
public static class Kyiv
{
    /// <summary>
    /// The zone by its tz database name, as PostgreSQL knows it: for counting months in SQL.
    /// </summary>
    public const string DatabaseTimeZone = "Europe/Kyiv";

    public static TimeZoneInfo TimeZone { get; } = Find();

    /// <summary>The same instant with the Kyiv offset of that moment (summer or winter time).</summary>
    public static DateTimeOffset ToLocal(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, TimeZone);

    /// <summary>The Kyiv date of an instant.</summary>
    public static DateOnly DateOf(DateTimeOffset value) => DateOnly.FromDateTime(ToLocal(value).DateTime);

    public static DateOnly Today(TimeProvider time) => DateOf(time.GetUtcNow());

    /// <summary>The instant a Kyiv day starts: 22:00 or 21:00 UTC the day before, by the season.</summary>
    public static DateTimeOffset StartOf(DateOnly day)
    {
        // Kyiv changes the clock at 03:00 or 04:00, so midnight always exists and is never repeated.
        var midnight = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, TimeZone.GetUtcOffset(midnight)).ToUniversalTime();
    }

    private static TimeZoneInfo Find()
    {
        foreach (var id in new[] { "Europe/Kyiv", "Europe/Kiev", "FLE Standard Time" })
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone))
            {
                return zone;
            }
        }
        return TimeZoneInfo.Utc;
    }
}
