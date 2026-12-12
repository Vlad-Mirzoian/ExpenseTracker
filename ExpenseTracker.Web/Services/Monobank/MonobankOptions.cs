using System.ComponentModel.DataAnnotations;

namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// The <c>Monobank</c> configuration section. Validated at startup.
/// </summary>
public sealed class MonobankOptions
{
    public const string SectionName = "Monobank";

    /// <summary>The API root; must be absolute and end with «/».</summary>
    [Required]
    public Uri BaseUrl { get; set; } = new("https://api.monobank.ua/");

    [Range(typeof(TimeSpan), "00:00:05", "00:02:00")]
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    internal static bool HasValidBaseUrl(MonobankOptions options) =>
        options.BaseUrl is { IsAbsoluteUri: true } url
        && url.Scheme is "https" or "http"
        && url.AbsolutePath.EndsWith('/');
}
