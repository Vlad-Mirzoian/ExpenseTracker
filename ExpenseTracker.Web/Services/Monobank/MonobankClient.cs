namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// Typed client for the Monobank personal API (https://api.monobank.ua/docs/).
/// It never retries: Monobank allows one request per 60 seconds per token, so the caller decides
/// when the next attempt may happen.
/// </summary>
public sealed class MonobankClient(HttpClient http)
{
    /// <summary>The account id Monobank treats as the default hryvnia card.</summary>
    public const string DefaultAccount = "0";

    public async Task<IReadOnlyList<MonobankStatementItem>> GetStatementAsync(
        string token, string account, DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
    {
        var path = $"personal/statement/{Uri.EscapeDataString(account)}/{from.ToUnixTimeSeconds()}/{to.ToUnixTimeSeconds()}";
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Token", token);

        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await MonobankApiException.CreateAsync(response, cancellationToken);
        }
        return await response.Content.ReadFromJsonAsync<List<MonobankStatementItem>>(cancellationToken) ?? [];
    }
}
