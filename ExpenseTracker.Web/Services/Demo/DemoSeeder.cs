using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Services.Categorization;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.Web.Services.Demo;

/// <summary>
/// Creates the demo user at startup, with the history of the demo bank already loaded: the
/// background sync would need a request per minute for it. Later operations come through the
/// normal sync. An existing demo user is left as it is, with the groups and rules made since.
/// </summary>
public sealed class DemoSeeder(
    IServiceScopeFactory scopeFactory,
    DemoBank bank,
    TimeProvider time,
    IOptions<MonobankOptions> options,
    ILogger<DemoSeeder> logger) : IHostedService
{
    public const string UserName = "demo";
    public const string Password = "demo12345";

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var users = services.GetRequiredService<UserManager<AppUser>>();
        if (await users.FindByNameAsync(UserName) is not null)
        {
            return;
        }

        var connection = services.GetRequiredService<MonobankConnectionService>().CreateConnection(DemoBank.Token, bank.ClientInfo());
        var user = new AppUser { UserName = UserName, MonobankConnection = connection, CategorizedVersion = Categorizer.Version };
        var created = await users.CreateAsync(user, Password);
        if (!created.Succeeded)
        {
            throw new InvalidOperationException("The demo user could not be created: " + string.Join(" ", created.Errors.Select(e => e.Description)));
        }

        var db = services.GetRequiredService<AppDbContext>();
        var importer = services.GetRequiredService<TransactionImporter>();
        var now = time.GetUtcNow();
        var historyStart = now.AddMonths(-options.Value.HistoryMonths);
        foreach (var account in connection.Accounts.Where(a => a.IncludeInStats))
        {
            await importer.ImportAsync(account, bank.Statement(account.ExternalId, historyStart, now) ?? [], cancellationToken);
            account.SyncedUntil = now;
            account.BackfilledFrom = historyStart;
            account.BackfillDone = true;
            account.HoldsCheckedAt = now;
        }
        await db.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Demo mode: signed up «{UserName}» with password «{Password}»", UserName, Password);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
