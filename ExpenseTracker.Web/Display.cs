using System.Globalization;

namespace ExpenseTracker.Web;

/// <summary>
/// Formatting used by the pages. Numbers follow the request culture (uk-UA); times are shown in Kyiv time.
/// </summary>
public static class Display
{
    private static readonly TimeZoneInfo Kyiv = FindKyivTimeZone();

    public static string Money(decimal amount) => amount.ToString("N2", CultureInfo.CurrentCulture) + " грн";

    public static string Percent(double value) => value.ToString("F1", CultureInfo.CurrentCulture) + "%";

    public static string Date(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, Kyiv).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, Kyiv).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string DateTime(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, Kyiv).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    private static TimeZoneInfo FindKyivTimeZone()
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
