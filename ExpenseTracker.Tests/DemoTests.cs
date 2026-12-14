using System.Net;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Demo;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.Tests;

public sealed class DemoTests(DemoAppFixture fixture) : AppTestBase(fixture), IClassFixture<DemoAppFixture>
{
    [Fact]
    public async Task The_demo_user_starts_with_a_year_of_operations()
    {
        var client = await SignInAsync(DemoSeeder.UserName, DemoSeeder.Password);

        var page = await client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Null(page.MonobankAlert);
        Assert.Null(page.MonobankText("history"));

        var now = App.Time.GetUtcNow();
        var operations = await App.WithDbAsync(db => db.Transactions
            .Where(t => t.User.UserName == DemoSeeder.UserName)
            .Select(t => new { t.Date, t.Amount, t.CounterIban, Card = t.Account.ExternalId })
            .ToListAsync());
        Assert.True(operations.Count > 500, $"Only {operations.Count} operations.");
        Assert.True(operations.Min(o => o.Date) < now.AddMonths(-11));
        Assert.Contains(operations, o => o.Card == "demo-black" && o.Amount < 0 && o.CounterIban is not null);
        Assert.Contains(operations, o => o.Card == "demo-white" && o.Amount > 0 && o.CounterIban is not null);
        // Only the hryvnia cards count; the dollar card and the jar are not synced.
        Assert.All(operations, o => Assert.Contains(o.Card, new[] { "demo-black", "demo-white" }));
    }

    [Fact]
    public async Task Later_operations_and_settled_holds_come_through_the_normal_sync()
    {
        App.Time.Advance(TimeSpan.FromDays(2));
        await App.SyncForAsync(TimeSpan.FromMinutes(30));

        var now = App.Time.GetUtcNow();
        var bank = App.Services.GetRequiredService<DemoBank>();
        var from = now - TimeSpan.FromDays(4);
        // The sync reads new operations every PollInterval and holds again every
        // HoldRecheckInterval, so it may not have seen yet what happened at the bank since. The
        // clock starts at the real time, so those bands are left out: operations newer than the
        // last poll, and whether a hold settled for holds that settled after the last recheck.
        var polledUntil = now - App.Services.GetRequiredService<IOptions<MonobankOptions>>().Value.PollInterval - TimeSpan.FromMinutes(1);
        var settledBy = now - DemoBank.HoldPeriod;
        var recheckedBy = settledBy - MonobankSchedule.HoldRecheckInterval - TimeSpan.FromMinutes(1);
        bool? Hold(DateTimeOffset at, bool hold) => at > recheckedBy && at <= settledBy ? null : hold;

        var holds = new List<bool?>();
        foreach (var card in new[] { "demo-black", "demo-white" })
        {
            var expected = bank.Statement(card, from, polledUntil)!
                .Select(i => (i.Id, Hold: Hold(DateTimeOffset.FromUnixTimeSeconds(i.Time), i.Hold)))
                .OrderBy(i => i.Id, StringComparer.Ordinal)
                .ToList();
            var stored = (await App.WithDbAsync(db => db.Transactions
                    .Where(t => t.Account.ExternalId == card && t.Date >= from && t.Date <= polledUntil)
                    .Select(t => new { t.ExternalId, t.Date, t.Hold })
                    .ToListAsync()))
                .Select(t => (Id: t.ExternalId, Hold: Hold(t.Date, t.Hold)))
                .OrderBy(t => t.Id, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(expected, stored);
            holds.AddRange(stored.Select(t => t.Hold));
        }
        // Holds of the last day and a half are there, and older ones came back settled.
        Assert.Contains(true, holds);
        Assert.Contains(false, holds);
    }
}
