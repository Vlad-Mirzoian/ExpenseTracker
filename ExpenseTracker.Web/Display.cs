using System.Globalization;

namespace ExpenseTracker.Web;

/// <summary>
/// Formatting used by the pages. Numbers follow the request culture (uk-UA); times are shown in Kyiv time.
/// </summary>
public static class Display
{
    public static string Money(decimal amount) => amount.ToString("N2", CultureInfo.CurrentCulture) + " грн";

    public static string Percent(double value) => value.ToString("F1", CultureInfo.CurrentCulture) + "%";

    public static string Date(DateTimeOffset value) =>
        Kyiv.ToLocal(value).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    public static string Time(DateTimeOffset value) =>
        Kyiv.ToLocal(value).ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string DateTime(DateTimeOffset value) =>
        Kyiv.ToLocal(value).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);
}
