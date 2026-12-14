using System.Net;
using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Monobank;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class MonobankSyncTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(10);

    private DateTimeOffset Now => App.Time.GetUtcNow();

    [Fact]
    public async Task Sign_up_reads_the_accounts_and_counts_only_hryvnia_cards()
    {
        FakeMonobankAccount dollars = null!;
        var user = await SignUpAsync(bank: b =>
        {
            dollars = b.AddCard(currencyCode: 840);
            b.AddJar("На відпустку");
        });

        var accounts = await App.WithDbAsync(db => db.BankAccounts
            .Where(a => a.UserId == user.Id)
            .OrderBy(a => a.Kind).ThenByDescending(a => a.CurrencyCode)
            .Select(a => new { a.Title, a.IncludeInStats })
            .ToListAsync());
        Assert.Equal(
            [($"Чорна картка ··{user.Bank.Card.Last4}", true), ($"Чорна картка ··{dollars.Last4} (USD)", false), ("Банка «На відпустку»", false)],
            accounts.Select(a => (a.Title, a.IncludeInStats)));

        var connection = await App.WithDbAsync(db => db.MonobankConnections.SingleAsync(c => c.UserId == user.Id));
        Assert.Equal("Тестовий Клієнт", connection.ClientName);
        Assert.Equal(Now + MonobankSchedule.RequestInterval, connection.NextRequestAt);
        Assert.Single(App.Monobank.RequestsWithToken(user.MonobankToken));
    }

    [Fact]
    public async Task Lists_that_come_as_null_are_read_as_empty()
    {
        var token = NewToken();
        App.Monobank.AddClient(token, withCard: false);
        App.Monobank.Override = request => request.Headers.TryGetValues("X-Token", out var values) && values.Single() == token
            ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"clientId":"nulls","name":"Без банок","webHookUrl":"","accounts":[{"id":"acc-nulls","currencyCode":980,"type":"black","maskedPan":null}],"jars":null}""",
                    System.Text.Encoding.UTF8, "application/json"),
            }
            : null;
        try
        {
            var client = App.CreatePageClient();
            await client.GetAsync("/Auth/Register");
            var result = await client.PostAsync("/Auth/Register",
                ("Input.UserName", NewUserName()),
                ("Input.Password", Password),
                ("Input.ConfirmPassword", Password),
                ("Input.MonobankToken", token));
            Assert.Equal("/", result.RedirectPath);
        }
        finally
        {
            App.Monobank.Override = null;
        }

        Assert.Equal("Чорна картка", await App.WithDbAsync(db => db.BankAccounts
            .Where(a => a.ExternalId == "acc-nulls")
            .Select(a => a.Title)
            .SingleAsync()));
    }

    [Fact]
    public async Task A_token_Monobank_rejects_is_a_form_error_and_creates_nothing()
    {
        var client = App.CreatePageClient();
        var userName = NewUserName();

        await client.GetAsync("/Auth/Register");
        var page = await client.PostAsync("/Auth/Register",
            ("Input.UserName", userName),
            ("Input.Password", Password),
            ("Input.ConfirmPassword", Password),
            ("Input.MonobankToken", NewToken()));

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains("Monobank не прийняв цей токен. Перевірте, що його скопійовано повністю.", page.ValidationErrors);
        Assert.False(await App.WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == userName)));
    }

    [Fact]
    public async Task A_Monobank_account_is_connected_to_one_user_only()
    {
        var first = await SignUpAsync();
        var otherTokenOfTheSameClient = NewToken();
        App.Monobank.AddClient(otherTokenOfTheSameClient, first.Bank);
        var second = await SignUpAsync();

        foreach (var token in new[] { first.MonobankToken, otherTokenOfTheSameClient })
        {
            App.Time.Advance(MonobankSchedule.RequestInterval);
            var client = App.CreatePageClient();
            var userName = NewUserName();
            await client.GetAsync("/Auth/Register");
            var page = await client.PostAsync("/Auth/Register",
                ("Input.UserName", userName),
                ("Input.Password", Password),
                ("Input.ConfirmPassword", Password),
                ("Input.MonobankToken", token));
            Assert.Contains("Цей рахунок Monobank уже підключено до іншого облікового запису.", page.ValidationErrors);
            Assert.False(await App.WithDbAsync(db => db.Users.AnyAsync(u => u.UserName == userName)));
        }

        App.Time.Advance(MonobankSchedule.RequestInterval);
        await second.Client.GetAsync("/Account/Settings");
        var replaced = await second.Client.PostAsync("/Account/Settings?handler=ChangeToken", ("ChangeToken.NewToken", otherTokenOfTheSameClient));
        Assert.Contains("Цей рахунок Monobank уже підключено до іншого облікового запису.", replaced.ValidationErrors);
    }

    [Fact]
    public async Task An_account_connected_twice_before_the_rule_stays_with_the_user_who_reads_it_first()
    {
        // As before the rule: the first connection does not know its client id yet.
        var first = await SignUpAsync();
        await App.WithDbAsync(db => db.MonobankConnections
            .Where(c => c.UserId == first.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ClientId, (string?)null)));
        var token = NewToken();
        App.Monobank.AddClient(token, first.Bank);
        var second = await SignUpAsync(token);

        App.Time.Advance(MonobankSchedule.ClientInfoInterval);
        await App.SyncForAsync(TimeSpan.FromMinutes(2));

        var page = await first.Client.GetAsync("/");
        Assert.Equal("token-invalid", page.MonobankAlert);
        Assert.StartsWith("Цей рахунок Monobank уже підключено до іншого облікового запису.", page.MonobankText("token-invalid"));
        Assert.Null((await second.Client.GetAsync("/")).MonobankAlert);
    }

    [Fact]
    public async Task Mistakes_in_the_form_are_reported_without_asking_Monobank()
    {
        var existing = await SignUpAsync();
        var token = NewToken();
        App.Monobank.AddClient(token);
        var client = App.CreatePageClient();

        await client.GetAsync("/Auth/Register");
        var page = await client.PostAsync("/Auth/Register",
            ("Input.UserName", existing.UserName),
            ("Input.Password", "12345678"),
            ("Input.ConfirmPassword", "12345678"),
            ("Input.MonobankToken", token));

        Assert.Contains("Цей логін уже зайнятий.", page.ValidationErrors);
        Assert.Contains("Пароль має містити хоча б одну літеру.", page.ValidationErrors);
        Assert.Empty(App.Monobank.RequestsWithToken(token));
    }

    [Fact]
    public async Task The_history_loads_in_31_day_windows_within_the_rate_limit()
    {
        var start = Now;
        var user = await SignUpAsync(bank: b =>
        {
            // An operation every 3 days for 14 months, the newest a minute ago.
            for (var age = TimeSpan.FromMinutes(1); age < TimeSpan.FromDays(14 * 30.5); age += TimeSpan.FromDays(3))
            {
                b.Card.AddOperation(start - age, -100_00);
            }
        });

        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        var loading = await user.Client.GetAsync("/");
        Assert.Equal("Завантажуємо історію: 1 з 12 міс.", loading.MonobankText("history"));

        await App.SyncForAsync(TimeSpan.FromMinutes(25));

        var requests = App.Monobank.RequestsWithToken(user.MonobankToken);
        // No 429 (too often) and no 400 (window too long); never two requests within a minute.
        Assert.All(requests, r => Assert.Equal(HttpStatusCode.OK, r.Status));
        Assert.All(requests.Zip(requests.Skip(1)), pair => Assert.True(pair.Second.Time - pair.First.Time >= FakeMonobank.RateLimit));
        Assert.All(requests.Where(r => r.IsStatement), r => Assert.Equal(user.Bank.Card.Id, r.Account));

        var imported = (await App.WithDbAsync(db => db.Transactions
            .Where(t => t.UserId == user.Id)
            .Select(t => t.ExternalId)
            .ToListAsync())).ToHashSet();
        var operations = user.Bank.Card.Operations;
        // Everything of the last 12 months is there, nothing older than 12 months before the start.
        Assert.Subset(imported, operations.Where(o => Time(o) >= Now.AddMonths(-12)).Select(o => o.Id).ToHashSet());
        Assert.Superset(imported, operations.Where(o => Time(o) >= start.AddMonths(-12)).Select(o => o.Id).ToHashSet());

        Assert.True(await App.WithDbAsync(db => db.BankAccounts.Where(a => a.Id == user.CardId).Select(a => a.BackfillDone).SingleAsync()));
        var page = await user.Client.GetAsync("/");
        Assert.Null(page.MonobankText("history"));
        Assert.StartsWith("Оновлено", page.MonobankText("status"));
    }

    [Fact]
    public async Task New_operations_arrive_with_the_next_poll_and_a_settled_hold_keeps_its_row_and_manual_category()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromMinutes(15));

        var hold = user.Bank.Card.AddOperation(Now, -100_00, mcc: 5411, description: "АТБ", hold: true);
        await App.SyncForAsync(PollInterval + MonobankSchedule.TickInterval);

        var saved = await App.WithDbAsync(db => db.Transactions.SingleAsync(t => t.UserId == user.Id));
        Assert.Equal((hold.Id, true, -100m, Supermarkets), (saved.ExternalId, saved.Hold, saved.Amount, saved.CategoryId));

        await user.Client.GetAsync($"/Transactions?categoryId={Supermarkets}");
        await user.Client.PostAsync("/Transactions?handler=ChangeTransactionCategory",
            ("transactionId", saved.Id.ToString()), ("newCategoryId", Cafes.ToString()));
        user.Bank.Card.Replace(hold.Id, -95_00, "АТБ-Маркет", hold: false);
        await App.SyncForAsync(PollInterval + MonobankSchedule.TickInterval);

        var settled = await App.WithDbAsync(db => db.Transactions.SingleAsync(t => t.UserId == user.Id));
        Assert.Equal(
            (saved.Id, false, -95m, "АТБ-Маркет", Cafes, true),
            (settled.Id, settled.Hold, settled.Amount, settled.Description, settled.CategoryId, settled.IsManuallyCategorized));
    }

    [Fact]
    public async Task Holds_are_read_again_until_the_bank_settles_or_cancels_them()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromSeconds(90));
        var settles = user.Bank.Card.AddOperation(Now, -100_00, mcc: 7011, description: "Готель", hold: true);
        var cancelled = user.Bank.Card.AddOperation(Now, -500_00, mcc: 7011, description: "Застава", hold: true);
        await App.SyncForAsync(PollInterval + TimeSpan.FromMinutes(2));
        Assert.Equal(2, await App.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == user.Id && t.Hold)));

        // Two days later. The polls meanwhile have moved on: each reads again only the last hour.
        App.Time.Advance(TimeSpan.FromDays(2));
        var now = Now;
        await App.WithDbAsync(db => db.BankAccounts
            .Where(a => a.Id == user.CardId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.SyncedUntil, now)));
        user.Bank.Card.Replace(settles.Id, -112_35, "Готель «Дністер»", hold: false);
        user.Bank.Card.Remove(cancelled.Id);

        await App.SyncForAsync(TimeSpan.FromMinutes(5));

        var rows = await App.WithDbAsync(db => db.Transactions
            .Where(t => t.UserId == user.Id)
            .Select(t => new { t.ExternalId, t.Hold, t.Amount, t.Description })
            .ToListAsync());
        Assert.Equal([(settles.Id, false, -112.35m, "Готель «Дністер»")], rows.Select(r => (r.ExternalId, r.Hold, r.Amount, r.Description)));
    }

    [Fact]
    public async Task Update_now_fetches_new_operations_before_the_poll_interval()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromMinutes(15));
        user.Bank.Card.AddOperation(Now, -42_00, mcc: 5814, description: "Кава");

        await user.Client.GetAsync("/");
        var result = await user.Client.PostAsync("/?period=3m&handler=Refresh");
        var page = await user.Client.FollowAsync(result);

        // Back to the overview of the same period.
        Assert.Equal("/?period=3m", result.RedirectPath);
        Assert.StartsWith("Оновлення заплановано", page.SuccessMessage);
        Assert.NotNull(page.MonobankText("refresh-pending"));

        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        Assert.True(await App.WithDbAsync(db => db.Transactions.AnyAsync(t => t.UserId == user.Id && t.Description == "Кава")));
        Assert.Null((await user.Client.GetAsync("/")).MonobankText("refresh-pending"));
    }

    [Fact]
    public async Task Too_many_requests_postpones_the_next_one()
    {
        var user = await SignUpAsync();
        App.Monobank.Override = request => TokenOf(request) == user.MonobankToken
            ? FakeMonobank.Error(HttpStatusCode.TooManyRequests, "Too many requests")
            : null;
        try
        {
            await App.SyncForAsync(TimeSpan.FromSeconds(75));
            var attempts = App.Monobank.RequestsWithToken(user.MonobankToken).Count;
            await App.SyncForAsync(MonobankSchedule.RateLimitedDelay - TimeSpan.FromSeconds(30));
            Assert.Equal(attempts, App.Monobank.RequestsWithToken(user.MonobankToken).Count);
        }
        finally
        {
            App.Monobank.Override = null;
        }

        await App.SyncForAsync(TimeSpan.FromSeconds(45));
        Assert.Equal(HttpStatusCode.OK, App.Monobank.RequestsWithToken(user.MonobankToken)[^1].Status);
    }

    [Fact]
    public async Task A_revoked_token_stops_the_sync_until_a_new_one_is_saved()
    {
        var user = await SignUpAsync();
        App.Monobank.RevokeToken(user.MonobankToken);

        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        var requests = App.Monobank.RequestsWithToken(user.MonobankToken).Count;
        await App.SyncForAsync(TimeSpan.FromMinutes(5));

        Assert.Equal(requests, App.Monobank.RequestsWithToken(user.MonobankToken).Count);
        Assert.Equal("token-invalid", (await user.Client.GetAsync("/")).MonobankAlert);

        await user.Client.GetAsync("/Account/Settings");
        var rejected = await user.Client.PostAsync("/Account/Settings?handler=ChangeToken", ("ChangeToken.NewToken", NewToken()));
        Assert.Contains("Monobank не прийняв цей токен. Перевірте, що його скопійовано повністю.", rejected.ValidationErrors);

        var newToken = NewToken();
        App.Monobank.AddClient(newToken, user.Bank);
        var saved = await user.Client.PostAsync("/Account/Settings?handler=ChangeToken", ("ChangeToken.NewToken", newToken));
        Assert.Equal("/Account/Settings", saved.RedirectPath);
        Assert.Equal("Токен збережено. Синхронізацію з Monobank відновлено.", (await user.Client.FollowAsync(saved)).SuccessMessage);

        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        Assert.Contains(App.Monobank.RequestsWithToken(newToken), r => r.IsStatement && r.Status == HttpStatusCode.OK);
        Assert.Null((await user.Client.GetAsync("/")).MonobankAlert);
    }

    [Fact]
    public async Task A_token_saved_while_a_request_with_the_old_one_is_on_its_way_stays()
    {
        var user = await SignUpAsync();
        var newToken = NewToken();
        App.Monobank.AddClient(newToken, user.Bank);
        var replaced = false;
        App.Monobank.Override = request =>
        {
            if (replaced || TokenOf(request) != user.MonobankToken)
            {
                return null;
            }
            // While the sync waits for Monobank, the user saves a new token, and the old one stops working.
            replaced = true;
            Assert.True(App.WithServiceAsync<MonobankConnectionService, bool>(async s => (await s.ReplaceTokenAsync(user.Id, newToken)).Succeeded)
                .GetAwaiter().GetResult());
            return FakeMonobank.Error(HttpStatusCode.Forbidden, "Unknown 'X-Token'");
        };
        try
        {
            await App.SyncForAsync(TimeSpan.FromSeconds(75));
        }
        finally
        {
            App.Monobank.Override = null;
        }

        Assert.True(replaced);
        Assert.Null((await user.Client.GetAsync("/")).MonobankAlert);
        await App.SyncForAsync(TimeSpan.FromSeconds(75));
        Assert.Contains(App.Monobank.RequestsWithToken(newToken), r => r.IsStatement && r.Status == HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_network_error_shows_a_warning_next_to_the_saved_data_until_the_next_success()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(NewTransaction(user.Id, Cafes, -60m, "Збережена"));
        App.Monobank.Override = request =>
        {
            if (TokenOf(request) == user.MonobankToken)
            {
                throw new HttpRequestException("Connection refused");
            }
            return null;
        };
        try
        {
            await App.SyncForAsync(TimeSpan.FromSeconds(75));
        }
        finally
        {
            App.Monobank.Override = null;
        }

        var page = await user.Client.GetAsync("/");
        Assert.Equal("error", page.MonobankAlert);
        Assert.Contains("Збережена", page.Text);

        await App.SyncForAsync(MonobankSchedule.ErrorDelay + MonobankSchedule.TickInterval);
        Assert.Null((await user.Client.GetAsync("/")).MonobankAlert);
    }

    [Fact]
    public async Task Windows_that_come_back_full_are_requested_again_until_complete()
    {
        var start = Now;
        var user = await SignUpAsync(bank: b =>
        {
            // 1200 operations in the last 25 days: a window returns only the newest 500.
            for (var i = 1; i <= 1200; i++)
            {
                b.Card.AddOperation(start - TimeSpan.FromMinutes(30 * i), -1_00);
            }
        });
        await App.SyncForAsync(TimeSpan.FromMinutes(20));
        Assert.Equal(1200, await CountAsync(user));

        // 700 late operations within the last hour: the next poll is cut short and the rest is fetched again.
        var now = Now;
        for (var i = 1; i <= 700; i++)
        {
            user.Bank.Card.AddOperation(now - TimeSpan.FromSeconds(i), -1_00);
        }
        await App.SyncForAsync(PollInterval + TimeSpan.FromMinutes(3));

        Assert.Equal(1900, await CountAsync(user));
        Assert.All(App.Monobank.RequestsWithToken(user.MonobankToken), r => Assert.Equal(HttpStatusCode.OK, r.Status));
    }

    [Fact]
    public async Task Only_counted_accounts_are_synced_and_shown()
    {
        FakeMonobankAccount jar = null!, dollars = null!;
        var user = await SignUpAsync(bank: b =>
        {
            jar = b.AddJar("Подарунки");
            dollars = b.AddCard(currencyCode: 840);
        });
        jar.AddOperation(Now - TimeSpan.FromDays(1), 500_00, mcc: 4829, description: "Поповнення банки");
        user.Bank.Card.AddOperation(Now - TimeSpan.FromDays(1), -200_00, mcc: 5411, description: "Сільпо");
        await App.SyncForAsync(TimeSpan.FromMinutes(3));

        Assert.DoesNotContain(App.Monobank.RequestsWithToken(user.MonobankToken), r => r.Account == jar.Id || r.Account == dollars.Id);
        Assert.Equal((200m, 0m), await TotalsAsync(user));

        var jarId = await AccountIdAsync(user, jar);
        var dollarsId = await AccountIdAsync(user, dollars);
        var settings = await user.Client.GetAsync("/Account/Settings");
        Assert.True(settings.Document.QuerySelector($"input[value='{dollarsId}']")!.HasAttribute("disabled"));

        // The dollar account cannot be counted even if the form says so.
        var saved = await user.Client.PostAsync("/Account/Settings?handler=SaveAccounts",
            ("includedAccountIds", user.CardId.ToString()), ("includedAccountIds", jarId.ToString()), ("includedAccountIds", dollarsId.ToString()));
        Assert.Equal("Рахунки збережено.", (await user.Client.FollowAsync(saved)).SuccessMessage);
        await App.SyncForAsync(TimeSpan.FromMinutes(3));

        Assert.Contains(App.Monobank.RequestsWithToken(user.MonobankToken), r => r.Account == jar.Id);
        Assert.DoesNotContain(App.Monobank.RequestsWithToken(user.MonobankToken), r => r.Account == dollars.Id);
        Assert.Equal((200m, 500m), await TotalsAsync(user));

        await user.Client.PostAsync("/Account/Settings?handler=SaveAccounts", ("includedAccountIds", jarId.ToString()));
        Assert.Equal((0m, 500m), await TotalsAsync(user));
    }

    [Fact]
    public async Task An_unexpected_failure_of_one_user_neither_stops_the_others_nor_repeats_the_request()
    {
        var failing = await SignUpAsync();
        var other = await SignUpAsync();
        other.Bank.Card.AddOperation(Now - TimeSpan.FromHours(1), -30_00, description: "Інший користувач");
        // Both are due in the same round, the failing one first.
        App.Time.Advance(MonobankSchedule.RequestInterval);
        await SetNextRequestAtAsync(failing, Now - TimeSpan.FromSeconds(2));
        await SetNextRequestAtAsync(other, Now - TimeSpan.FromSeconds(1));
        App.Monobank.Override = request => TokenOf(request) == failing.MonobankToken
            ? throw new InvalidOperationException("Something nobody expected")
            : null;
        try
        {
            await App.SyncAsync();

            Assert.True(await App.WithDbAsync(db => db.Transactions.AnyAsync(t => t.UserId == other.Id && t.Description == "Інший користувач")));
            Assert.Equal("error", (await failing.Client.GetAsync("/")).MonobankAlert);
            // The failed request used the slot: no new attempt for a while.
            var attempts = App.Monobank.RequestsWithToken(failing.MonobankToken).Count;
            await App.SyncForAsync(MonobankSchedule.ErrorDelay - TimeSpan.FromSeconds(30));
            Assert.Equal(attempts, App.Monobank.RequestsWithToken(failing.MonobankToken).Count);
        }
        finally
        {
            App.Monobank.Override = null;
        }

        await App.SyncForAsync(TimeSpan.FromMinutes(1));
        Assert.Null((await failing.Client.GetAsync("/")).MonobankAlert);
    }

    [Fact]
    public async Task An_account_whose_operations_cannot_be_saved_waits_longer_after_each_failure()
    {
        FakeMonobankAccount broken = null!;
        var user = await SignUpAsync(bank: b => broken = b.AddCard(type: "white"));
        broken.AddOperation(Now - TimeSpan.FromHours(1), -10_00, description: "Не зберегти");
        // The database refuses this operation, as it would a value it cannot store.
        await App.WithDbAsync(db => db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION refuse_operation() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW."Description" = 'Не зберегти' THEN RAISE EXCEPTION 'refused'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER refuse_operation BEFORE INSERT ON "Transactions" FOR EACH ROW EXECUTE FUNCTION refuse_operation();
            """));
        try
        {
            await App.SyncForAsync(TimeSpan.FromMinutes(30));

            // Failures 5 and then 10 minutes apart; the fourth attempt is due 20 minutes after the third.
            Assert.Equal(3, App.Monobank.RequestsWithToken(user.MonobankToken).Count(r => r.Account == broken.Id));
            Assert.Equal(3, await App.WithDbAsync(db => db.BankAccounts
                .Where(a => a.UserId == user.Id && a.ExternalId == broken.Id)
                .Select(a => a.FailedAttempts)
                .SingleAsync()));
        }
        finally
        {
            await App.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(
                """DROP TRIGGER refuse_operation ON "Transactions"; DROP FUNCTION refuse_operation();"""));
        }
    }

    [Fact]
    public async Task Update_now_does_not_wait_for_an_account_that_waits_after_failures()
    {
        FakeMonobankAccount refused = null!;
        var user = await SignUpAsync(bank: b => refused = b.AddCard(type: "white"));
        App.Monobank.Override = request => request.RequestUri!.AbsolutePath.Contains(refused.Id, StringComparison.Ordinal)
            ? FakeMonobank.Error(HttpStatusCode.BadRequest, "Invalid account")
            : null;
        try
        {
            await App.SyncForAsync(TimeSpan.FromMinutes(20));
            await user.Client.GetAsync("/");
            await user.Client.PostAsync("/?handler=Refresh");
            await App.SyncForAsync(TimeSpan.FromMinutes(2));

            // The other card is updated; the refused one waits for its time and says why.
            var page = await user.Client.GetAsync("/");
            Assert.Null(page.MonobankText("refresh-pending"));
            Assert.NotNull(page.MonobankText("error"));
            Assert.NotNull(page.Document.QuerySelector("form[action*='handler=Refresh'] button"));
        }
        finally
        {
            App.Monobank.Override = null;
        }
    }

    [Fact]
    public async Task An_account_Monobank_keeps_refusing_waits_longer_and_does_not_hold_up_the_other_accounts()
    {
        FakeMonobankAccount refused = null!;
        var user = await SignUpAsync(bank: b => refused = b.AddCard(type: "white"));
        App.Monobank.Override = request => request.RequestUri!.AbsolutePath.Contains(refused.Id, StringComparison.Ordinal)
            ? FakeMonobank.Error(HttpStatusCode.BadRequest, "Invalid account")
            : null;
        try
        {
            await App.SyncForAsync(TimeSpan.FromMinutes(15));
            user.Bank.Card.AddOperation(Now, -70_00, description: "Пізніша покупка");
            await App.SyncForAsync(TimeSpan.FromMinutes(15));

            // The other card is synced and polled as usual.
            Assert.True(await App.WithDbAsync(db => db.Transactions.AnyAsync(t => t.UserId == user.Id && t.Description == "Пізніша покупка")));
            var requests = App.Monobank.RequestsWithToken(user.MonobankToken);
            // The refused card waits 5, 10, 20 minutes after its failures.
            var refusedRequests = requests.Where(r => r.Account == refused.Id).ToList();
            Assert.Equal(3, refusedRequests.Count);
            // After its first failure the list of accounts is read again, in case it was closed.
            Assert.Contains(requests, r => r.Path == "/personal/client-info" && r.Time > refusedRequests[0].Time);
            Assert.Equal($"Біла картка ··{refused.Last4}: Monobank повернув помилку (400). Спробуємо ще раз за кілька хвилин. Показано збережені дані.",
                (await user.Client.GetAsync("/")).MonobankText("error"));
        }
        finally
        {
            App.Monobank.Override = null;
        }

        await App.SyncForAsync(TimeSpan.FromMinutes(25));
        Assert.Contains(App.Monobank.RequestsWithToken(user.MonobankToken), r => r.Account == refused.Id && r.Status == HttpStatusCode.OK);
        Assert.Null((await user.Client.GetAsync("/")).MonobankAlert);
    }

    [Fact]
    public async Task Text_PostgreSQL_would_reject_is_cleaned_before_saving()
    {
        var user = await SignUpAsync();
        // A NUL character, and a comment one character too long that would be cut inside an emoji.
        user.Bank.Card.Add(new MonobankStatementItem
        {
            Id = "op-text-" + Guid.NewGuid().ToString("N")[..8],
            Time = (Now - TimeSpan.FromHours(1)).ToUnixTimeSeconds(),
            Description = "Кава\0",
            Mcc = 5814,
            Amount = -50_00,
            OperationAmount = -50_00,
            CurrencyCode = 980,
            Comment = new string('a', Transaction.CommentMaxLength - 1) + "🎉",
        });

        await App.SyncForAsync(TimeSpan.FromSeconds(75));

        var saved = await App.WithDbAsync(db => db.Transactions.SingleAsync(t => t.UserId == user.Id));
        Assert.Equal("Кава", saved.Description);
        Assert.Equal(new string('a', Transaction.CommentMaxLength - 1), saved.Comment);
    }

    [Fact]
    public async Task Transfers_between_counted_cards_are_neither_expenses_nor_income()
    {
        FakeMonobankAccount white = null!;
        var user = await SignUpAsync(bank: b => white = b.AddCard(type: "white"));
        var black = user.Bank.Card;
        var at = Now - TimeSpan.FromDays(1);
        black.AddOperation(at, -5000_00, mcc: 4829, description: "На білу картку", counterIban: white.Iban);
        white.AddOperation(at, 5000_00, mcc: 4829, description: "З чорної картки", counterIban: black.Iban);
        black.AddOperation(at, -200_00, mcc: 5411, description: "Сільпо");
        black.AddOperation(at, -300_00, mcc: 4829, description: "Олені", counterIban: "UA213223130000026007233566001");
        await App.SyncForAsync(TimeSpan.FromMinutes(4));

        Assert.Equal((500m, 0m), await TotalsAsync(user));

        // When the white card is not counted, money sent to it is spent, as with a jar.
        await user.Client.PostAsync("/Account/Settings?handler=SaveAccounts", ("includedAccountIds", user.CardId.ToString()));
        Assert.Equal((5500m, 0m), await TotalsAsync(user));
    }

    [Fact]
    public async Task Pages_never_call_Monobank()
    {
        var user = await SignUpAsync();

        await user.Client.GetAsync("/");
        await user.Client.GetAsync($"/Transactions?categoryId={Cafes}");
        await user.Client.GetAsync("/Account/Settings");

        // Only the token check at sign-up.
        Assert.Single(App.Monobank.RequestsWithToken(user.MonobankToken));
    }

    [Fact]
    public async Task Without_a_public_address_there_are_no_webhooks()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromMinutes(2));

        Assert.DoesNotContain(App.Monobank.RequestsWithToken(user.MonobankToken), r => r.Path == "/personal/webhook");
        Assert.Equal(HttpStatusCode.NotFound, (await App.CreatePageClient().GetAsync("/webhooks/monobank/anything")).Status);
        Assert.Equal("Нові операції завантажуються періодично, у фоні.",
            (await user.Client.GetAsync("/Account/Settings")).MonobankText("webhook"));
    }

    private static DateTimeOffset Time(MonobankStatementItem item) => DateTimeOffset.FromUnixTimeSeconds(item.Time);

    private static string? TokenOf(HttpRequestMessage request) =>
        request.Headers.TryGetValues("X-Token", out var values) ? values.Single() : null;

    private Task SetNextRequestAtAsync(TestUser user, DateTimeOffset at) =>
        App.WithDbAsync(db => db.MonobankConnections
            .Where(c => c.UserId == user.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.NextRequestAt, at)));

    private Task<int> CountAsync(TestUser user) =>
        App.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == user.Id));

    private Task<Guid> AccountIdAsync(TestUser user, FakeMonobankAccount account) =>
        App.WithDbAsync(db => db.BankAccounts
            .Where(a => a.UserId == user.Id && a.ExternalId == account.Id)
            .Select(a => a.Id)
            .SingleAsync());

    private async Task<(decimal Expenses, decimal Income)> TotalsAsync(TestUser user)
    {
        var overview = await App.WithServiceAsync<TransactionService, Overview>(s => s.GetOverviewAsync(user.Id, AllTime(), []));
        return (overview.Totals.Expenses, overview.Totals.Income);
    }

    [Fact]
    public async Task While_data_is_on_its_way_the_status_asks_again_and_then_offers_the_new_data()
    {
        var user = await SignUpAsync(bank: b => b.Card.AddOperation(Now - TimeSpan.FromDays(40), -100_00));

        var status = (await user.Client.GetAsync("/")).Document.GetElementById("sync-status")!;
        Assert.Equal("every 30s", status.GetAttribute("hx-trigger"));
        var poll = status.GetAttribute("hx-get")!;
        Assert.Contains("handler=SyncStatus", poll);

        var still = await user.Client.GetAsHtmxAsync(poll);
        Assert.Equal("every 30s", still.Document.GetElementById("sync-status")?.GetAttribute("hx-trigger"));
        Assert.Null(still.MonobankText("fresh"));

        await App.SyncForAsync(TimeSpan.FromMinutes(25));

        var done = await user.Client.GetAsHtmxAsync(poll);
        Assert.Null(done.Document.GetElementById("sync-status")!.GetAttribute("hx-trigger"));
        Assert.Equal("Є нові дані. Показати", done.MonobankText("fresh"));
        var page = await user.Client.GetAsync("/");
        Assert.Null(page.Document.GetElementById("sync-status")!.GetAttribute("hx-get"));
        Assert.Null(page.MonobankText("fresh"));
    }
}
