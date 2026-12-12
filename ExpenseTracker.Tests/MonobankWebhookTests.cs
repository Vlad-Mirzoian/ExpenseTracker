using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class MonobankWebhookTests(WebhookAppFixture fixture) : AppTestBase(fixture), IClassFixture<WebhookAppFixture>
{
    private const string WebhookPrefix = WebhookAppFixture.PublicBaseUrl + "webhooks/monobank/";

    [Fact]
    public async Task The_webhook_is_registered_after_sign_up_and_its_address_answers()
    {
        var user = await SignUpAsync();

        await App.SyncForAsync(TimeSpan.FromSeconds(75));

        Assert.StartsWith(WebhookPrefix, user.Bank.WebHookUrl);
        Assert.Equal("Нові операції надходять одразу (вебхук Monobank увімкнено).",
            (await user.Client.GetAsync("/Account/Settings")).MonobankText("webhook"));
        using var http = CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(new Uri(user.Bank.WebHookUrl!).PathAndQuery)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync("/webhooks/monobank/not-a-secret")).StatusCode);
    }

    [Fact]
    public async Task An_operation_from_the_webhook_is_imported_once_even_if_polling_sees_it_too()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        var item = user.Bank.Card.AddOperation(App.Time.GetUtcNow(), -55_00, mcc: 5814, description: "Lavazza");

        using var http = CreateClient();
        using var response = await PostEventAsync(http, user.Bank.WebHookUrl!, user.Bank.Card.Id, item);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await App.SyncAsync();

        Assert.Equal(Cafes, await App.WithDbAsync(db => db.Transactions
            .Where(t => t.UserId == user.Id && t.ExternalId == item.Id)
            .Select(t => t.CategoryId)
            .SingleAsync()));

        // The history and the polls return the same operation.
        await App.SyncForAsync(TimeSpan.FromMinutes(15));
        Assert.Equal(1, await App.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == user.Id)));
        var webhookEvent = await App.WithDbAsync(db => db.MonobankWebhookEvents.SingleAsync(e => e.UserId == user.Id));
        Assert.Equal((true, null), (webhookEvent.ProcessedAt is not null, webhookEvent.Error));
    }

    [Fact]
    public async Task Unknown_secrets_and_malformed_bodies_are_refused()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        using var http = CreateClient();

        using var unknown = await PostEventAsync(http, WebhookPrefix + "not-a-secret", user.Bank.Card.Id, user.Bank.Card.AddOperation(App.Time.GetUtcNow(), -1_00));
        using var malformed = await http.PostAsync(new Uri(user.Bank.WebHookUrl!).PathAndQuery, new StringContent("not json"));

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.False(await App.WithDbAsync(db => db.MonobankWebhookEvents.AnyAsync(e => e.UserId == user.Id)));
    }

    [Fact]
    public async Task Events_for_accounts_that_are_not_counted_are_skipped()
    {
        FakeMonobankAccount jar = null!;
        var user = await SignUpAsync(bank: b => jar = b.AddJar("Подарунки"));
        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        using var http = CreateClient();

        using var response = await PostEventAsync(http, user.Bank.WebHookUrl!, jar.Id, jar.AddOperation(App.Time.GetUtcNow(), 100_00));
        await App.SyncAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, await App.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == user.Id)));
        Assert.Equal("Рахунок не синхронізується.",
            await App.WithDbAsync(db => db.MonobankWebhookEvents.Where(e => e.UserId == user.Id).Select(e => e.Error).SingleAsync()));
    }

    [Fact]
    public async Task An_event_that_cannot_be_imported_does_not_hold_up_the_others()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        // A time no date can hold: importing it throws.
        var broken = new MonobankStatementItem { Id = "op-broken-" + Guid.NewGuid().ToString("N")[..8], Time = long.MaxValue / 2, Amount = -1_00 };
        var good = user.Bank.Card.AddOperation(App.Time.GetUtcNow(), -20_00, description: "Справжня");

        using var http = CreateClient();
        (await PostEventAsync(http, user.Bank.WebHookUrl!, user.Bank.Card.Id, broken)).Dispose();
        App.Time.Advance(TimeSpan.FromSeconds(1));
        (await PostEventAsync(http, user.Bank.WebHookUrl!, user.Bank.Card.Id, good)).Dispose();
        await App.SyncAsync();

        Assert.True(await App.WithDbAsync(db => db.Transactions.AnyAsync(t => t.UserId == user.Id && t.ExternalId == good.Id)));
        var events = await App.WithDbAsync(db => db.MonobankWebhookEvents
            .Where(e => e.UserId == user.Id)
            .OrderBy(e => e.ReceivedAt)
            .Select(e => new { Processed = e.ProcessedAt != null, e.Error })
            .ToListAsync());
        Assert.Equal([(true, "Не вдалося імпортувати подію."), (true, null)], events.Select(e => (e.Processed, e.Error)));
    }

    [Fact]
    public async Task A_webhook_Monobank_now_sends_to_another_secret_is_registered_again()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        // E.g. another user registered the same token before that was refused.
        var foreign = WebhookPrefix + MonobankWebhooks.NewSecret();
        user.Bank.WebHookUrl = foreign;

        App.Time.Advance(MonobankSchedule.ClientInfoInterval);
        await App.SyncForAsync(TimeSpan.FromMinutes(3));

        Assert.StartsWith(WebhookPrefix, user.Bank.WebHookUrl);
        Assert.NotEqual(foreign, user.Bank.WebHookUrl);
        using var http = CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(new Uri(user.Bank.WebHookUrl!).PathAndQuery)).StatusCode);
    }

    [Fact]
    public async Task While_the_webhook_works_new_operations_are_polled_rarely()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromMinutes(20));
        var statements = StatementCount(user);

        await App.SyncForAsync(TimeSpan.FromHours(1));

        Assert.Equal(statements, StatementCount(user));
    }

    private int StatementCount(TestUser user) => App.Monobank.RequestsWithToken(user.MonobankToken).Count(r => r.IsStatement);

    private HttpClient CreateClient() => App.CreateClient(new WebApplicationFactoryClientOptions
    {
        AllowAutoRedirect = false,
        BaseAddress = new Uri("https://localhost"),
    });

    private static Task<HttpResponseMessage> PostEventAsync(HttpClient http, string webhookUrl, string account, MonobankStatementItem item) =>
        http.PostAsJsonAsync(
            new Uri(webhookUrl).PathAndQuery,
            new { type = "StatementItem", data = new { account, statementItem = item } },
            JsonSerializerOptions.Web);
}
