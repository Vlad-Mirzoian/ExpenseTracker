namespace ExpenseTracker.Web;

/// <summary>
/// Kyiv time: dates and times are shown in it, and days and months are counted in it.
/// </summary>
public static class Kyiv
{
    public static TimeZoneInfo TimeZone { get; } = Find();

    /// <summary>The same instant with the Kyiv offset of that moment (summer or winter time).</summary>
    public static DateTimeOffset ToLocal(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, TimeZone);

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
