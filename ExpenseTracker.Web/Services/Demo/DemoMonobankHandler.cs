using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ExpenseTracker.Web.Services.Monobank;

namespace ExpenseTracker.Web.Services.Demo;

/// <summary>
/// Answers the requests of <see cref="MonobankClient"/> in the demo mode instead of Monobank.
/// Other tokens get 503, so a real connection in the same database is left as it is (not marked invalid).
/// </summary>
public sealed class DemoMonobankHandler(DemoBank bank) : HttpMessageHandler
{
    /// <summary>Monobank accepts statement windows of up to 31 days and 1 hour.</summary>
    private static readonly TimeSpan MaxWindow = TimeSpan.FromSeconds(2_682_000);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = request.Headers.TryGetValues("X-Token", out var values) ? values.FirstOrDefault() : null;
        if (token != DemoBank.Token)
        {
            return Task.FromResult(Error(HttpStatusCode.ServiceUnavailable, "Demo mode: only the demo client is available"));
        }

        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Get && path == "/personal/client-info")
        {
            return Task.FromResult(Json(bank.ClientInfo()));
        }
        if (request.Method == HttpMethod.Post && path == "/personal/webhook")
        {
            return Task.FromResult(Json(new { status = "ok" }));
        }
        if (request.Method == HttpMethod.Get && path.StartsWith("/personal/statement/", StringComparison.Ordinal)
            && path.Split('/') is [_, _, _, var account, var fromText, var toText]
            && long.TryParse(fromText, CultureInfo.InvariantCulture, out var fromSeconds)
            && long.TryParse(toText, CultureInfo.InvariantCulture, out var toSeconds))
        {
            var from = DateTimeOffset.FromUnixTimeSeconds(fromSeconds);
            var to = DateTimeOffset.FromUnixTimeSeconds(toSeconds);
            if (to < from || to - from > MaxWindow)
            {
                return Task.FromResult(Error(HttpStatusCode.BadRequest, "Period must be no more than 31 days"));
            }
            return Task.FromResult(bank.Statement(Uri.UnescapeDataString(account), from, to) is { } items
                ? Json(items.Take(MonobankClient.MaxStatementItems))
                : Error(HttpStatusCode.BadRequest, "Invalid account"));
        }
        return Task.FromResult(Error(HttpStatusCode.NotFound, "Unknown method"));
    }

    private static HttpResponseMessage Error(HttpStatusCode status, string description) =>
        Json(new { errorDescription = description }, status);

    private static HttpResponseMessage Json<T>(T body, HttpStatusCode status = HttpStatusCode.OK) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json"),
    };
}
