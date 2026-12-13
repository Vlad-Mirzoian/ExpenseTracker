using System.Net;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Demo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        foreach (var card in new[] { "demo-black", "demo-white" })
        {
            var expected = bank.Statement(card, now - TimeSpan.FromDays(4), now)!
                .Select(i => (i.Id, i.Hold))
                .OrderBy(i => i.Id, StringComparer.Ordinal)
                .ToList();
            var from = now - TimeSpan.FromDays(4);
            var stored = (await App.WithDbAsync(db => db.Transactions
                    .Where(t => t.Account.ExternalId == card && t.Date >= from)
                    .Select(t => new { t.ExternalId, t.Hold })
                    .ToListAsync()))
                .Select(t => (Id: t.ExternalId, t.Hold))
                .OrderBy(t => t.Id, StringComparer.Ordinal)
                .ToList();
            Assert.Equal(expected, stored);
        }
    }
}
