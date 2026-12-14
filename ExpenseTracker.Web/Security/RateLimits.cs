using System.Globalization;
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

    /// <summary>The settings forms that check the password or a token; saving accounts is not limited.</summary>
    public static readonly IReadOnlySet<string> SecretHandlers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "ChangeToken", "ConnectMonobank", "DisconnectMonobank", "ChangeLogin", "ChangePassword", "DeleteAccount",
    };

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
                context, 5, TimeSpan.FromMinutes(10), SecretHandlers.Contains(context.Request.Query["handler"].ToString())));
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
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permits, Window = window, QueueLimit = 0 });
    }
}
