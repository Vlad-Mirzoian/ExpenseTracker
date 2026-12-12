using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>
/// The webhook endpoint <c>/webhooks/monobank/{secret}</c>. Each connection has its own random
/// secret; only its SHA-256 is stored. Mapped only when <see cref="MonobankOptions.PublicBaseUrl"/> is set.
/// </summary>
public static class MonobankWebhooks
{
    public const string PathPrefix = "webhooks/monobank/";

    /// <summary>A statement item is well under a kilobyte.</summary>
    public const long MaxBodyBytes = 64 * 1024;

    public static Uri Url(Uri publicBaseUrl, string secret) => new(publicBaseUrl, PathPrefix + secret);

    /// <summary>
    /// Whether Monobank sends this connection's events to us: the URL is ours and carries the
    /// connection's own secret (not, e.g., one of another user with the same token).
    /// </summary>
    public static bool IsConnectionUrl(Uri publicBaseUrl, string? secretHash, string? webhookUrl)
    {
        var prefix = new Uri(publicBaseUrl, PathPrefix).AbsoluteUri;
        return secretHash is not null
               && webhookUrl is not null
               && webhookUrl.StartsWith(prefix, StringComparison.Ordinal)
               && HashSecret(webhookUrl[prefix.Length..]) == secretHash;
    }

    public static string NewSecret() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string HashSecret(string secret) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));

    public static IEndpointRouteBuilder MapMonobankWebhooks(this IEndpointRouteBuilder endpoints)
    {
        var webhook = endpoints.MapGroup("/" + PathPrefix + "{secret}").AllowAnonymous();

        // Monobank checks the address with a GET request and accepts only 200.
        webhook.MapGet("", async (string secret, AppDbContext db, CancellationToken cancellationToken) =>
            await FindUserAsync(db, secret, cancellationToken) is null ? Results.NotFound() : Results.Ok());

        // Monobank waits 5 seconds for 200, then retries after 60 and 600 seconds and turns the
        // webhook off. So the event is only stored here; the background sync imports it.
        webhook.MapPost("", async (string secret, HttpContext context, AppDbContext db, TimeProvider time, CancellationToken cancellationToken) =>
        {
            var userId = await FindUserAsync(db, secret, cancellationToken);
            if (userId is null)
            {
                return Results.NotFound();
            }

            var payload = await ReadBodyAsync(context, cancellationToken);
            if (payload is null)
            {
                return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
            }
            if (!IsJsonObject(payload))
            {
                return Results.BadRequest();
            }

            db.MonobankWebhookEvents.Add(new MonobankWebhookEvent
            {
                Id = Guid.CreateVersion7(),
                UserId = userId.Value,
                Payload = payload,
                ReceivedAt = time.GetUtcNow(),
            });
            await db.SaveChangesAsync(cancellationToken);
            return Results.Ok();
        });

        return endpoints;
    }

    private static async Task<Guid?> FindUserAsync(AppDbContext db, string secret, CancellationToken cancellationToken)
    {
        if (secret.Length > 100)
        {
            return null;
        }
        var hash = HashSecret(secret);
        return await db.MonobankConnections
            .Where(c => c.WebhookSecretHash == hash)
            .Select(c => (Guid?)c.UserId)
            .SingleOrDefaultAsync(cancellationToken);
    }

    /// <returns>The body, or <c>null</c> when it is larger than <see cref="MaxBodyBytes"/>.</returns>
    private static async Task<string?> ReadBodyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength > MaxBodyBytes)
        {
            return null;
        }
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeLimit)
        {
            sizeLimit.MaxRequestBodySize = MaxBodyBytes;
        }

        try
        {
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            return await reader.ReadToEndAsync(cancellationToken);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null;
        }
    }

    private static bool IsJsonObject(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
