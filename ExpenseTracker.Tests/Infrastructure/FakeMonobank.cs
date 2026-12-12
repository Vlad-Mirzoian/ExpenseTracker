using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace ExpenseTracker.Tests.Infrastructure;

public sealed record MonobankRequest(HttpMethod Method, string Path, string? Token);

/// <summary>
/// Stands in for api.monobank.ua: records every request and answers with <see cref="Responder"/>.
/// </summary>
public sealed class FakeMonobank : HttpMessageHandler
{
    private readonly ConcurrentQueue<MonobankRequest> requests = new();

    public Func<HttpRequestMessage, HttpResponseMessage> Responder { get; set; } = _ => Json("[]");

    public IReadOnlyList<MonobankRequest> RequestsWithToken(string token) =>
        requests.Where(r => r.Token == token).ToList();

    public void RespondWithStatement(params object[] items)
    {
        var body = JsonSerializer.Serialize(items);
        Responder = _ => Json(body);
    }

    public void RespondWithError(HttpStatusCode status, string description)
    {
        var body = JsonSerializer.Serialize(new { errorDescription = description });
        Responder = _ => Json(body, status);
    }

    /// <summary>A statement item as Monobank sends it; the amount is in kopiyky.</summary>
    public static object Item(string id, long amount, int mcc, DateTimeOffset time, string description = "Операція") => new
    {
        id,
        time = time.ToUnixTimeSeconds(),
        description,
        mcc,
        originalMcc = mcc,
        hold = false,
        amount,
        operationAmount = amount,
        currencyCode = 980,
        commissionRate = 0,
        cashbackAmount = 0,
        balance = 100_000_00,
    };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = request.Headers.TryGetValues("X-Token", out var values) ? values.Single() : null;
        requests.Enqueue(new MonobankRequest(request.Method, request.RequestUri!.AbsolutePath, token));
        return Task.FromResult(Responder(request));
    }

    // The same instance serves every HttpClient the factory creates; nothing to release.
    protected override void Dispose(bool disposing)
    {
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
}
