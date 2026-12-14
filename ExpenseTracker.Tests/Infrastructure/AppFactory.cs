using ExpenseTracker.Data;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace ExpenseTracker.Tests.Infrastructure;

/// <summary>
/// The app on its own database, with a fake clock and a fake Monobank. The background sync
/// worker is off unless asked for: tests run sync rounds themselves, see <see cref="SyncAsync"/>.
/// </summary>
public sealed class AppFactory : WebApplicationFactory<Program>
{
    private readonly string connectionString;
    private readonly IReadOnlyDictionary<string, string?> settings;
    private readonly bool runWorker;
    private readonly string environment;
    private readonly bool fakeBank;

    /// <param name="fakeBank">Answer Monobank requests with <see cref="Monobank"/>; off to keep the app's own handler (demo mode).</param>
    public AppFactory(
        string connectionString, IReadOnlyDictionary<string, string?>? settings = null, bool runWorker = false,
        string environment = "Testing", bool fakeBank = true)
    {
        this.connectionString = connectionString;
        this.settings = settings ?? new Dictionary<string, string?>();
        this.runWorker = runWorker;
        this.environment = environment;
        this.fakeBank = fakeBank;
        Monobank = new FakeMonobank(Time)
        {
            // Monobank checks a webhook address with a GET request: here it reaches the test server.
            CheckWebhookUrl = async url =>
            {
                using var client = CreateClient(new WebApplicationFactoryClientOptions
                {
                    AllowAutoRedirect = false,
                    BaseAddress = new Uri("https://localhost"),
                });
                using var response = await client.GetAsync(url.PathAndQuery);
                return response.StatusCode;
            },
        };
    }

    /// <summary>Starts at the current time in whole seconds, as PostgreSQL and Unix time keep it.</summary>
    public FakeTimeProvider Time { get; } = new(DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds()));

    public FakeMonobank Monobank { get; }

    public PageClient CreatePageClient() => new(CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = true,
    }));

    /// <summary>One round of the background sync, as the worker runs it.</summary>
    public Task SyncAsync() => WithServiceAsync<MonobankSyncService, int>(async sync =>
    {
        await sync.RunDueAsync();
        return 0;
    });

    /// <summary>Lets <paramref name="duration"/> pass on the fake clock, with a sync round every 15 seconds.</summary>
    public async Task SyncForAsync(TimeSpan duration)
    {
        for (var elapsed = TimeSpan.Zero; elapsed < duration; elapsed += MonobankSchedule.TickInterval)
        {
            Time.Advance(MonobankSchedule.TickInterval);
            await SyncAsync();
        }
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public Task WithDbAsync(Func<AppDbContext, Task> action) =>
        WithDbAsync(async db =>
        {
            await action(db);
            return 0;
        });

    public async Task<T> WithServiceAsync<TService, T>(Func<TService, Task<T>> action)
        where TService : notnull
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(environment);
        builder.UseSetting("ConnectionStrings:DefaultConnection", connectionString);
        // appsettings.json logs at Information; keep the test output to warnings and errors.
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        // Tests sign up and post forms far more often than people do; RateLimitTests turn limits on.
        builder.UseSetting("RateLimits:Enabled", "false");
        foreach (var (key, value) in settings)
        {
            builder.UseSetting(key, value);
        }
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Time);
            if (fakeBank)
            {
                services.AddHttpClient<MonobankClient>().ConfigurePrimaryHttpMessageHandler(() => Monobank);
            }
            // Check the security stamp on every request, so a test sees other sessions end at once.
            services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
            if (!runWorker)
            {
                services.Remove(services.Single(d =>
                    d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(MonobankSyncWorker)));
            }
        });
    }
}
