namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// Typed client for the Monobank personal API (https://api.monobank.ua/docs/).
/// It never retries: Monobank allows one request per 60 seconds per token, so the caller decides
/// when the next attempt may happen.
/// </summary>
public sealed class MonobankClient(HttpClient http)
{
    /// <summary>The longest statement window Monobank accepts is 31 days and 1 hour.</summary>
    public static readonly TimeSpan MaxStatementWindow = TimeSpan.FromDays(31);

    /// <summary>Older API docs: a statement returns at most this many operations, newest first.</summary>
    public const int MaxStatementItems = 500;

    public async Task<MonobankClientInfo> GetClientInfoAsync(string token, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "personal/client-info");
        return await SendAsync<MonobankClientInfo>(request, token, cancellationToken) ?? new MonobankClientInfo();
    }

    public async Task<IReadOnlyList<MonobankStatementItem>> GetStatementAsync(
        string token, string account, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
    {
        var path = $"personal/statement/{Uri.EscapeDataString(account)}/{from.ToUnixTimeSeconds()}/{to.ToUnixTimeSeconds()}";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        return await SendAsync<List<MonobankStatementItem>>(request, token, cancellationToken) ?? [];
    }

    /// <summary>
    /// Sets the webhook URL. Monobank checks it with a GET request, which must return 200, before it answers.
    /// </summary>
    public async Task SetWebhookAsync(string token, Uri webhookUrl, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "personal/webhook")
        {
            Content = JsonContent.Create(new { webHookUrl = webhookUrl.AbsoluteUri }),
        };
        await SendAsync<object>(request, token, cancellationToken, readBody: false);
    }

    private async Task<T?> SendAsync<T>(
        HttpRequestMessage request, string token, CancellationToken cancellationToken, bool readBody = true)
    {
        request.Headers.Add("X-Token", token);
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await MonobankApiException.CreateAsync(response, cancellationToken);
        }
        return readBody ? await response.Content.ReadFromJsonAsync<T>(cancellationToken) : default;
    }
}
