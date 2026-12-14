using System.Net;
using System.Text.Json;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

namespace ExpenseTracker.Tests.Infrastructure;

/// <summary>
/// A browser-like client for the Razor Pages: keeps cookies, takes the antiforgery token from the
/// last page it loaded and posts forms with it.
/// </summary>
public sealed class PageClient(HttpClient http)
{
    private static readonly HtmlParser Parser = new();
    private string? antiforgeryToken;

    public async Task<PageResult> GetAsync(string url)
    {
        using var response = await http.GetAsync(url);
        return await ReadAsync(response);
    }

    /// <summary>Gets a file as it comes: the status, the content headers and the bytes.</summary>
    public async Task<(HttpStatusCode Status, System.Net.Http.Headers.HttpContentHeaders Headers, byte[] Body)> DownloadAsync(string url)
    {
        using var response = await http.GetAsync(url);
        var body = await response.Content.ReadAsByteArrayAsync();
        return (response.StatusCode, response.Content.Headers, body);
    }

    /// <summary>Gets as htmx does, e.g. after a filter changes: the app answers with a part of the page.</summary>
    public async Task<PageResult> GetAsHtmxAsync(string url)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Add("HX-Request", "true");
        using var response = await http.SendAsync(request);
        return await ReadAsync(response);
    }

    /// <summary>Posts a form. Load a page with a form first: its token is sent along.</summary>
    public async Task<PageResult> PostAsync(string url, params (string Name, string Value)[] fields)
    {
        var token = antiforgeryToken ?? throw new InvalidOperationException("Load a page with a form before posting.");
        var form = fields
            .Select(f => KeyValuePair.Create(f.Name, f.Value))
            .Append(KeyValuePair.Create("__RequestVerificationToken", token));
        using var response = await http.PostAsync(url, new FormUrlEncodedContent(form));
        return await ReadAsync(response);
    }

    /// <summary>
    /// Posts as htmx does: the antiforgery token goes in the header the layout sets on
    /// &lt;body hx-headers&gt;, not in the form.
    /// </summary>
    public async Task<PageResult> PostAsHtmxAsync(string url, params (string Name, string Value)[] fields)
    {
        var token = antiforgeryToken ?? throw new InvalidOperationException("Load a page with a form before posting.");
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent(fields.Select(f => KeyValuePair.Create(f.Name, f.Value))),
        };
        request.Headers.Add("HX-Request", "true");
        request.Headers.Add(Web.Security.AntiforgerySetup.HeaderName, token);
        using var response = await http.SendAsync(request);
        return await ReadAsync(response);
    }

    /// <summary>Loads the page a redirect points to.</summary>
    public Task<PageResult> FollowAsync(PageResult redirect) =>
        GetAsync(redirect.RedirectPath ?? throw new InvalidOperationException($"Not a redirect: {redirect.Status}."));

    private async Task<PageResult> ReadAsync(HttpResponseMessage response)
    {
        var html = await response.Content.ReadAsStringAsync();
        var document = await Parser.ParseDocumentAsync(html);
        var token = document.QuerySelector("input[name=__RequestVerificationToken]")?.GetAttribute("value");
        if (token is not null)
        {
            antiforgeryToken = token;
        }
        var htmx = response.Headers
            .Where(h => h.Key.StartsWith("HX-", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(h => h.Key, h => h.Value.Single(), StringComparer.OrdinalIgnoreCase);
        return new PageResult(response.StatusCode, response.Headers.Location, document, [.. response.Headers.Vary], htmx);
    }
}

/// <param name="Vary">The request headers the answer depends on.</param>
/// <param name="Htmx">The headers that tell htmx what to do, such as HX-Trigger or HX-Refresh.</param>
public sealed record PageResult(
    HttpStatusCode Status, Uri? Location, IHtmlDocument Document, IReadOnlyList<string> Vary, IReadOnlyDictionary<string, string> Htmx)
{
    /// <summary>The events htmx raises once it has the answer.</summary>
    public string? Trigger => Htmx.GetValueOrDefault("HX-Trigger");

    /// <summary>The message htmx shows after a change (see Htmx.Toast).</summary>
    public (string Message, bool IsError)? Toast => Trigger is null
        ? null
        : JsonDocument.Parse(Trigger).RootElement.TryGetProperty("toast", out var toast)
            ? (toast.GetProperty("message").GetString()!, toast.GetProperty("isError").GetBoolean())
            : null;

    /// <summary>The redirect target as a path with query, e.g. <c>/Transactions?period=all&amp;categoryId=...</c>.</summary>
    public string? RedirectPath => Location switch
    {
        null => null,
        { IsAbsoluteUri: true } absolute => absolute.PathAndQuery,
        var relative => relative.OriginalString,
    };

    public string? SuccessMessage => Document.QuerySelector("[data-flash=success]")?.TextContent.Trim();

    public string? ErrorMessage => Document.QuerySelector("[data-flash=error]")?.TextContent.Trim();

    /// <summary>The Monobank banner above the statistics: <c>token-invalid</c>, <c>error</c> or <c>null</c>.</summary>
    public string? MonobankAlert => Document
        .QuerySelector("[data-monobank=token-invalid], [data-monobank=error]")?
        .GetAttribute("data-monobank");

    /// <summary>The text of the element with this <c>data-monobank</c> value, whitespace collapsed.</summary>
    public string? MonobankText(string part) =>
        Document.QuerySelector($"[data-monobank={part}]") is { } element
            ? string.Join(' ', element.TextContent.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            : null;

    /// <summary>Validation messages next to fields and in the summary.</summary>
    public IReadOnlyList<string> ValidationErrors => Document
        .QuerySelectorAll(".field-validation-error, .validation-summary-errors li")
        .Select(e => e.TextContent.Trim())
        .Where(text => text.Length > 0)
        .ToList();

    public string Text => Document.Body?.TextContent ?? string.Empty;
}
