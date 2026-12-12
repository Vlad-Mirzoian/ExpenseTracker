using System.Net;
using System.Text.Json;

namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// Monobank answered with an error status. The message never contains the token.
/// </summary>
public sealed class MonobankApiException(HttpStatusCode statusCode, string? errorDescription)
    : Exception($"Monobank API returned {(int)statusCode}: {errorDescription ?? "no description"}")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    /// <summary>The <c>errorDescription</c> field of the response, if there was one.</summary>
    public string? ErrorDescription { get; } = errorDescription;

    public bool IsRateLimited => StatusCode == HttpStatusCode.TooManyRequests;

    public bool IsInvalidToken =>
        StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
        || ErrorDescription?.Contains("X-Token", StringComparison.OrdinalIgnoreCase) == true;

    internal static async Task<MonobankApiException> CreateAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string? description = null;
        try
        {
            var body = await response.Content.ReadFromJsonAsync<ErrorBody>(cancellationToken);
            description = body?.ErrorDescription;
        }
        catch (JsonException)
        {
            // Not JSON (e.g. an HTML page from a proxy): the status code is all we have.
        }
        return new MonobankApiException(response.StatusCode, description);
    }

    private sealed record ErrorBody(string? ErrorDescription);
}
