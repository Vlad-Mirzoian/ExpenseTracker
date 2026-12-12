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

    /// <summary>How far back the history is loaded for a new account.</summary>
    [Range(1, 36)]
    public int HistoryMonths { get; set; } = 12;

    /// <summary>How often new operations are fetched when webhooks are off.</summary>
    [Range(typeof(TimeSpan), "00:02:00", "1.00:00:00")]
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The address Monobank can reach this app at, e.g. <c>https://money.example.com/</c>.
    /// When set, every connection registers a webhook and new operations arrive at once;
    /// polling then only runs as a safety net. Must be https and end with «/».
    /// </summary>
    public Uri? PublicBaseUrl { get; set; }

    public bool WebhooksEnabled => PublicBaseUrl is not null;

    internal static bool HasValidBaseUrl(MonobankOptions options) =>
        options.BaseUrl is { IsAbsoluteUri: true } url
        && url.Scheme is "https" or "http"
        && url.AbsolutePath.EndsWith('/');

    internal static bool HasValidPublicBaseUrl(MonobankOptions options) =>
        options.PublicBaseUrl is null
        || (options.PublicBaseUrl is { IsAbsoluteUri: true, Scheme: "https" } url && url.AbsolutePath.EndsWith('/'));
}
