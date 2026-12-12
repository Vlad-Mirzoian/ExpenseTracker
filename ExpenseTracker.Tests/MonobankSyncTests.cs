using System.Net;
using ExpenseTracker.Data;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class MonobankSyncTests(AppFixture fixture) : AppTestBase(fixture)
{
    [Fact]
    public async Task Opening_the_overview_imports_the_last_30_days()
    {
        var user = await SignUpAsync();
        var now = App.Time.GetUtcNow();
        App.Monobank.RespondWithStatement(
            FakeMonobank.Item("op-1", -123_45, 5411, now.AddHours(-1), "Сільпо"),
            FakeMonobank.Item("op-2", -50_00, 9999, now.AddHours(-2), "Невідомий MCC"),
            FakeMonobank.Item("op-3", 1000_00, 0, now.AddHours(-3), "Поповнення"));

        var page = await user.Client.GetAsync("/");

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.False(page.HasSyncWarning);
        var request = Assert.Single(App.Monobank.RequestsWithToken(user.MonobankToken));
        var to = now.ToUnixTimeSeconds();
        Assert.Equal($"/personal/statement/0/{to - (long)TimeSpan.FromDays(30).TotalSeconds}/{to}", request.Path);

        var imported = await App.WithDbAsync(db => db.Transactions
            .Where(t => t.UserId == user.Id)
            .OrderBy(t => t.ExternalId)
            .Select(t => new { t.ExternalId, t.Amount, t.CategoryId })
            .ToListAsync());
        Assert.Equal(
            [("op-1", -123.45m, Supermarkets), ("op-2", -50m, BuiltInCategories.Other), ("op-3", 1000m, BuiltInCategories.Other)],
            imported.Select(t => (t.ExternalId, t.Amount, t.CategoryId)));
    }

    [Fact]
    public async Task Monobank_is_asked_at_most_once_a_minute()
    {
        var user = await SignUpAsync();

        await user.Client.GetAsync("/");
        await user.Client.GetAsync($"/?categoryId={Cafes}");
        App.Time.Advance(TimeSpan.FromSeconds(59));
        await user.Client.GetAsync("/");
        Assert.Single(App.Monobank.RequestsWithToken(user.MonobankToken));

        App.Time.Advance(TimeSpan.FromSeconds(2));
        await user.Client.GetAsync("/");
        Assert.Equal(2, App.Monobank.RequestsWithToken(user.MonobankToken).Count);
    }

    [Fact]
    public async Task A_repeated_statement_adds_only_new_operations()
    {
        var user = await SignUpAsync();
        var now = App.Time.GetUtcNow();
        var first = FakeMonobank.Item("dup-1", -10_00, 5411, now.AddHours(-2));
        App.Monobank.RespondWithStatement(first);
        await user.Client.GetAsync("/");

        App.Time.Advance(TimeSpan.FromMinutes(2));
        App.Monobank.RespondWithStatement(first, FakeMonobank.Item("dup-2", -20_00, 5411, now.AddMinutes(1)));
        await user.Client.GetAsync("/");

        var ids = await App.WithDbAsync(db => db.Transactions.Where(t => t.UserId == user.Id).Select(t => t.ExternalId).OrderBy(id => id).ToListAsync());
        Assert.Equal(["dup-1", "dup-2"], ids);
    }

    [Fact]
    public async Task A_Monobank_error_shows_a_warning_and_the_saved_data()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(NewTransaction(user.Id, Cafes, -60m, "Збережена"));
        App.Monobank.RespondWithError(HttpStatusCode.Forbidden, "Unknown 'X-Token'");

        var page = await user.Client.GetAsync($"/?categoryId={Cafes}");

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.True(page.HasSyncWarning);
        Assert.Contains("Збережена", page.Text);
    }

    [Fact]
    public async Task Settings_page_does_not_call_Monobank()
    {
        var user = await SignUpAsync();

        await user.Client.GetAsync("/Account/Settings");

        Assert.Empty(App.Monobank.RequestsWithToken(user.MonobankToken));
    }
}
