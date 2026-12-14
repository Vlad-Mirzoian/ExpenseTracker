using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.Web.Security;

/// <summary>The <c>RateLimits</c> configuration section.</summary>
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimits";

    /// <summary>On by default; the tests turn it off where they post the same forms many times.</summary>
    public bool Enabled { get; set; } = true;
}

/// <summary>
/// Limits on the forms that check a password or a Monobank token, per client address: guessing
/// stays slow even across accounts, where the lockout of one account does not help. Only posts
/// count. Behind a reverse proxy the client address needs ASPNETCORE_FORWARDEDHEADERS_ENABLED
/// (README), or every client shares the proxy's limit. Too many posts get 429 and a page that says
/// how long to wait.
/// </summary>
public static class RateLimits
{
    public const string SignIn = "sign-in";
    public const string SignUp = "sign-up";
    public const string Secrets = "secrets";

    /// <summary>
    /// The one settings form that checks neither the password nor a token. Every other post to the
    /// settings counts, so that a form added later is limited without being listed here.
    /// </summary>
    public const string UnlimitedSettingsHandler = "SaveAccounts";

    public static IServiceCollection AddAppRateLimits(this IServiceCollection services)
    {
        services.AddOptions<RateLimitOptions>().BindConfiguration(RateLimitOptions.SectionName);
        return services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter =
                        ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                }
                return ValueTask.CompletedTask;
            };
            options.AddPolicy(SignIn, context => PerClient(context, 10, TimeSpan.FromMinutes(1)));
            options.AddPolicy(SignUp, context => PerClient(context, 5, TimeSpan.FromMinutes(10)));
            options.AddPolicy(Secrets, context => PerClient(
                context, 5, TimeSpan.FromMinutes(10),
                !string.Equals(HandlerName(context), UnlimitedSettingsHandler, StringComparison.OrdinalIgnoreCase)));
        });
    }

    private static RateLimitPartition<string> PerClient(HttpContext context, int permits, TimeSpan window, bool applies = true)
    {
        var enabled = context.RequestServices.GetRequiredService<IOptions<RateLimitOptions>>().Value.Enabled;
        if (!enabled || !applies || !HttpMethods.IsPost(context.Request.Method))
        {
            return RateLimitPartition.GetNoLimiter(string.Empty);
        }
        return RateLimitPartition.GetFixedWindowLimiter(
            ClientKey(context.Connection.RemoteIpAddress),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });
    }

    /// <summary>
    /// Whose attempts these are. An IPv6 client usually has a whole /64 and could take a new
    /// address for each attempt, so it counts as its /64.
    /// </summary>
    public static string ClientKey(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }
        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return address.ToString();
        }
        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

    /// <summary>
    /// The handler Razor Pages runs, chosen as it chooses: the route value, otherwise the first
    /// <c>handler</c> in the query (a repeated key must not slip past the limit).
    /// </summary>
    private static string? HandlerName(HttpContext context) =>
        Convert.ToString(context.GetRouteValue("handler"), CultureInfo.InvariantCulture) is { Length: > 0 } fromRoute
            ? fromRoute
            : context.Request.Query["handler"] is { Count: > 0 } values ? values[0] : null;
}
