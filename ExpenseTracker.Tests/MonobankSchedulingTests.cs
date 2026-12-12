using ExpenseTracker.Data.Model;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

/// <summary>Has its own database: the test fills it with many connections.</summary>
public sealed class MonobankSchedulingTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    private DateTimeOffset Now => App.Time.GetUtcNow();

    [Fact]
    public async Task Connections_with_nothing_to_do_do_not_crowd_out_the_ones_that_have_work()
    {
        // More connections than one round handles, all with nothing to do and due long ago.
        var idleIds = Enumerable.Range(0, MonobankSyncService.BatchSize + 20).Select(_ => Guid.CreateVersion7()).ToList();
        await App.WithDbAsync(async db =>
        {
            foreach (var id in idleIds)
            {
                var name = "idle" + Guid.NewGuid().ToString("N")[..12];
                db.Users.Add(new AppUser
                {
                    Id = id,
                    UserName = name,
                    NormalizedUserName = name.ToUpperInvariant(),
                    SecurityStamp = Guid.NewGuid().ToString("N"),
                    MonobankConnection = new MonobankConnection
                    {
                        ProtectedToken = "not used",
                        CreatedAt = Now,
                        Status = MonobankConnectionStatus.Active,
                        LastClientInfoAt = Now,
                        NextRequestAt = Now - TimeSpan.FromDays(1),
                    },
                });
            }
            await db.SaveChangesAsync();
        });
        var user = await SignUpAsync();
        user.Bank.Card.AddOperation(Now - TimeSpan.FromHours(1), -10_00, description: "Перша");

        await App.SyncForAsync(TimeSpan.FromMinutes(2));

        Assert.True(await App.WithDbAsync(db => db.Transactions.AnyAsync(t => t.UserId == user.Id && t.Description == "Перша")));
        // Each idle connection was looked at once and then left alone.
        var now = Now;
        Assert.Equal(idleIds.Count, await App.WithDbAsync(db => db.MonobankConnections.CountAsync(c => idleIds.Contains(c.UserId) && c.IdleUntil > now)));
    }

    [Fact]
    public async Task Asking_for_an_update_wakes_an_idle_connection()
    {
        var user = await SignUpAsync();
        await SyncUntilIdleAsync(user);
        user.Bank.Card.AddOperation(Now, -42_00, mcc: 5814, description: "Кава");

        await user.Client.GetAsync("/");
        await user.Client.PostAsync("/?handler=Refresh");
        await App.SyncForAsync(TimeSpan.FromSeconds(30));

        Assert.True(await App.WithDbAsync(db => db.Transactions.AnyAsync(t => t.UserId == user.Id && t.Description == "Кава")));
    }

    [Fact]
    public async Task Counting_another_account_wakes_an_idle_connection()
    {
        FakeMonobankAccount jar = null!;
        var user = await SignUpAsync(bank: b => jar = b.AddJar("Подарунки"));
        jar.AddOperation(Now - TimeSpan.FromDays(1), 500_00, mcc: 4829, description: "Поповнення банки");
        await SyncUntilIdleAsync(user);
        var jarId = await App.WithDbAsync(db => db.BankAccounts
            .Where(a => a.UserId == user.Id && a.ExternalId == jar.Id)
            .Select(a => a.Id)
            .SingleAsync());

        await user.Client.PostAsync("/Account/Settings?handler=SaveAccounts",
            ("includedAccountIds", user.CardId.ToString()), ("includedAccountIds", jarId.ToString()));
        await App.SyncForAsync(TimeSpan.FromSeconds(30));

        Assert.True(await App.WithDbAsync(db => db.Transactions.AnyAsync(t => t.UserId == user.Id && t.Description == "Поповнення банки")));
    }

    /// <summary>Syncs until the history is loaded and the connection has nothing left to do.</summary>
    private async Task SyncUntilIdleAsync(TestUser user)
    {
        for (var i = 0; i < 40; i++)
        {
            await App.SyncForAsync(TimeSpan.FromMinutes(1));
            var now = Now;
            if (await App.WithDbAsync(db => db.MonobankConnections.AnyAsync(c => c.UserId == user.Id && c.IdleUntil > now + TimeSpan.FromMinutes(1))))
            {
                return;
            }
        }
        Assert.Fail("The connection never ran out of work.");
    }
}
