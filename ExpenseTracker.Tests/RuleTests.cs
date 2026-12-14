using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Categorization;
using ExpenseTracker.Web.Services.Monobank;
using ExpenseTracker.Web.Services.Rules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ExpenseTracker.Tests;

public sealed class RuleTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(10);

    [Fact]
    public async Task A_rule_moves_saved_operations_but_not_the_ones_chosen_by_hand()
    {
        var user = await SignUpAsync();
        var first = NewTransaction(user.Id, Transfers, -300m, "Переказ", counterName: "Олена К.");
        var second = NewTransaction(user.Id, Transfers, -150m, "Олена К.");
        var manual = NewTransaction(user.Id, Other, -100m, "Олена К.");
        manual.IsManuallyCategorized = true;
        var unrelated = NewTransaction(user.Id, Transfers, -50m, "Петро");
        await AddTransactionsAsync(first, second, manual, unrelated);

        var result = await user.Client.PostAsync("/Rules?handler=Create",
            ("text", "Олена"), ("match", nameof(RuleMatch.Contains)), ("categoryId", Cafes.ToString()));

        Assert.Equal("/Rules", result.RedirectPath);
        var page = await user.Client.FollowAsync(result);
        Assert.Equal("Правило додано. Оновлено операцій: 2.", page.SuccessMessage);
        Assert.Contains("Операцій: 2", page.Text);
        var rule = await App.WithDbAsync(db => db.CategoryRules.SingleAsync(r => r.UserId == user.Id));
        Assert.Equal(("Олена", "олена"), (rule.Text, rule.Pattern));
        Assert.Equal((Cafes, rule.Id), await CategoryAsync(first.Id));
        Assert.Equal((Cafes, rule.Id), await CategoryAsync(second.Id));
        Assert.Equal((Other, (Guid?)null), await CategoryAsync(manual.Id));
        Assert.Equal((Transfers, (Guid?)null), await CategoryAsync(unrelated.Id));
        Assert.NotNull((await user.Client.GetAsync($"/Transactions?categoryId={Cafes}")).Document.QuerySelector("[data-mark=rule]"));
    }

    [Fact]
    public async Task Changing_and_deleting_a_rule_moves_its_operations()
    {
        var user = await SignUpAsync();
        var transaction = NewTransaction(user.Id, Supermarkets, -80m, "АТБ-Маркет");
        await AddTransactionsAsync(transaction);
        await user.Client.PostAsync("/Rules?handler=Create",
            ("text", "атб маркет"), ("match", nameof(RuleMatch.Equals)), ("categoryId", Cafes.ToString()));
        var ruleId = await App.WithDbAsync(db => db.CategoryRules.Where(r => r.UserId == user.Id).Select(r => r.Id).SingleAsync());
        Assert.Equal((Cafes, (Guid?)ruleId), await CategoryAsync(transaction.Id));

        var change = await user.Client.PostAsync("/Rules?handler=ChangeCategory", ("ruleId", ruleId.ToString()), ("categoryId", Other.ToString()));
        Assert.Equal("Категорію правила змінено. Оновлено операцій: 1.", (await user.Client.FollowAsync(change)).SuccessMessage);
        Assert.Equal((Other, (Guid?)ruleId), await CategoryAsync(transaction.Id));

        var delete = await user.Client.PostAsync("/Rules?handler=Delete", ("ruleId", ruleId.ToString()));
        Assert.Equal("Правило видалено. Оновлено операцій: 1.", (await user.Client.FollowAsync(delete)).SuccessMessage);
        Assert.Equal((Supermarkets, (Guid?)null), await CategoryAsync(transaction.Id));
    }

    [Fact]
    public async Task Changing_one_operation_offers_a_rule_for_all_with_its_description()
    {
        var user = await SignUpAsync();
        var transactions = Enumerable.Range(1, 3)
            .Select(i => NewTransaction(user.Id, Supermarkets, -i, "АТБ", TimeSpan.FromHours(i)))
            .Append(NewTransaction(user.Id, Supermarkets, -5m, "Сільпо"))
            .ToArray();
        await AddTransactionsAsync(transactions);

        var change = await user.Client.PostAsync($"/Transactions?categoryId={Supermarkets}&handler=ChangeTransactionCategory",
            ("transactionId", transactions[0].Id.ToString()), ("newCategoryId", Cafes.ToString()));
        var page = await user.Client.FollowAsync(change);
        var offer = page.Document.QuerySelector("[data-rule-suggestion]");
        Assert.NotNull(offer);
        Assert.Contains("Операцій «АТБ» в інших категоріях: 2.", offer.TextContent);
        // The offer is shown once.
        Assert.Null((await user.Client.GetAsync($"/Transactions?categoryId={Supermarkets}")).Document.QuerySelector("[data-rule-suggestion]"));

        var accept = await user.Client.PostAsync($"/Transactions?categoryId={Supermarkets}&handler=CreateRuleFromTransaction",
            ("transactionId", transactions[0].Id.ToString()));

        Assert.Equal("Правило збережено. Оновлено операцій: 3.", (await user.Client.FollowAsync(accept)).SuccessMessage);
        var rule = await App.WithDbAsync(db => db.CategoryRules.SingleAsync(r => r.UserId == user.Id));
        Assert.Equal((RuleMatch.Equals, "АТБ", "атб", Cafes), (rule.Match, rule.Text, rule.Pattern, rule.CategoryId));
        foreach (var transaction in transactions[..3])
        {
            var saved = await TransactionAsync(transaction.Id);
            Assert.Equal((Cafes, rule.Id, false), (saved.CategoryId, saved.CategoryRuleId, saved.IsManuallyCategorized));
        }
        Assert.Equal((Supermarkets, (Guid?)null), await CategoryAsync(transactions[3].Id));
    }

    [Fact]
    public async Task No_offer_when_no_other_operation_would_change()
    {
        var user = await SignUpAsync();
        var transaction = NewTransaction(user.Id, Supermarkets, -1m, "Унікальний магазин");
        await AddTransactionsAsync(transaction);

        var change = await user.Client.PostAsync("/Transactions?handler=ChangeTransactionCategory",
            ("transactionId", transaction.Id.ToString()), ("newCategoryId", Cafes.ToString()));

        Assert.Null((await user.Client.FollowAsync(change)).Document.QuerySelector("[data-rule-suggestion]"));
    }

    [Fact]
    public async Task Imported_operations_follow_the_rules()
    {
        var user = await SignUpAsync();
        await App.SyncForAsync(TimeSpan.FromMinutes(15));
        await user.Client.PostAsync("/Rules?handler=Create",
            ("text", "glovo"), ("match", nameof(RuleMatch.Contains)), ("categoryId", BuiltInCategories.ForMcc(4215).Id.ToString()));

        var item = user.Bank.Card.AddOperation(Now, -250_00, mcc: 5814, description: "Pay*Glovo Kyiv");
        await App.SyncForAsync(PollInterval + MonobankSchedule.TickInterval);

        var saved = await App.WithDbAsync(db => db.Transactions.SingleAsync(t => t.ExternalId == item.Id));
        Assert.Equal(BuiltInCategories.ForMcc(4215).Id, saved.CategoryId);
        Assert.NotNull(saved.CategoryRuleId);
        Assert.Equal(("pay glovo kyiv", "pay glovo kyiv"), (saved.MerchantKey, saved.SearchText));
    }

    /// <summary>
    /// The page that saves a rule categorizes what is saved; operations an import is saving at that
    /// moment were categorized with the old rules, so the import categorizes again after saving.
    /// </summary>
    [Fact]
    public async Task An_import_that_overlaps_a_rule_change_is_categorized_again()
    {
        var user = await SignUpAsync();
        var item = user.Bank.Card.AddOperation(Now, -90_00, mcc: 5411, description: "Novus");

        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var importer = scope.ServiceProvider.GetRequiredService<TransactionImporter>();
        var account = await db.BankAccounts.SingleAsync(a => a.Id == user.CardId);
        await importer.ImportAsync(account, [item]);

        // Meanwhile, the user adds a rule.
        await App.WithServiceAsync<RuleService, RuleChange>(s => s.CreateAsync(user.Id, "novus", RuleMatch.Equals, Cafes));

        await db.SaveChangesAsync();
        Assert.Equal(Supermarkets, (await App.WithDbAsync(db => db.Transactions.SingleAsync(t => t.ExternalId == item.Id))).CategoryId);
        await importer.RecheckRulesAsync();
        Assert.Equal(Cafes, (await App.WithDbAsync(db => db.Transactions.SingleAsync(t => t.ExternalId == item.Id))).CategoryId);
    }

    [Fact]
    public async Task After_a_new_categorization_version_the_worker_categorizes_again()
    {
        var user = await SignUpAsync();
        var transaction = NewTransaction(user.Id, Supermarkets, -40m, "АТБ");
        var manual = NewTransaction(user.Id, Cafes, -50m, "Сільпо");
        manual.IsManuallyCategorized = true;
        await AddTransactionsAsync(transaction, manual);
        // As if saved by an older version: no normalized text and another category.
        await App.WithDbAsync(async db =>
        {
            await db.Transactions.Where(t => t.UserId == user.Id).ExecuteUpdateAsync(s => s
                .SetProperty(t => t.MerchantKey, string.Empty)
                .SetProperty(t => t.SearchText, string.Empty)
                .SetProperty(t => t.CategoryId, Other));
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.CategorizedVersion, Categorizer.Version - 1));
        });

        await App.WithServiceAsync<CategorizationService, int>(s => s.RecategorizeOutdatedAsync());

        var saved = await TransactionAsync(transaction.Id);
        Assert.Equal((Supermarkets, "атб", "атб"), (saved.CategoryId, saved.MerchantKey, saved.SearchText));
        var savedManual = await TransactionAsync(manual.Id);
        Assert.Equal((Other, "сільпо", true), (savedManual.CategoryId, savedManual.MerchantKey, savedManual.IsManuallyCategorized));
        Assert.Equal(Categorizer.Version, await App.WithDbAsync(db => db.Users.Where(u => u.Id == user.Id).Select(u => u.CategorizedVersion).SingleAsync()));
    }

    [Theory]
    [InlineData("a", nameof(RuleMatch.Contains), "Для умови «містить» потрібно щонайменше 2 літери чи цифри.")]
    [InlineData("  ...  ", nameof(RuleMatch.Equals), "Вкажіть опис або його частину: хоча б одну літеру чи цифру.")]
    [InlineData("АТБ", "Everything", "Виберіть умову правила.")]
    // 150 characters that normalize to 300.
    [InlineData("㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏㎏", nameof(RuleMatch.Contains), "Текст правила має бути не довшим за 200 символів.")]
    public async Task Invalid_rules_are_not_saved(string text, string match, string error)
    {
        var user = await SignUpAsync();

        var result = await user.Client.PostAsync("/Rules?handler=Create", ("text", text), ("match", match), ("categoryId", Cafes.ToString()));

        Assert.Equal(error, (await user.Client.FollowAsync(result)).ErrorMessage);
        Assert.False(await App.WithDbAsync(db => db.CategoryRules.AnyAsync(r => r.UserId == user.Id)));
    }

    [Fact]
    public async Task The_same_rule_cannot_be_added_twice()
    {
        var user = await SignUpAsync();
        await user.Client.PostAsync("/Rules?handler=Create", ("text", "АТБ"), ("match", nameof(RuleMatch.Contains)), ("categoryId", Cafes.ToString()));

        var again = await user.Client.PostAsync("/Rules?handler=Create", ("text", "атб!"), ("match", nameof(RuleMatch.Contains)), ("categoryId", Other.ToString()));

        Assert.Equal("Таке правило вже є.", (await user.Client.FollowAsync(again)).ErrorMessage);
    }

    [Fact]
    public async Task Rules_belong_to_one_user()
    {
        var owner = await SignUpAsync();
        var stranger = await SignUpAsync();
        var strangersTransaction = NewTransaction(stranger.Id, Supermarkets, -10m, "АТБ");
        await AddTransactionsAsync(strangersTransaction);
        await owner.Client.PostAsync("/Rules?handler=Create", ("text", "атб"), ("match", nameof(RuleMatch.Equals)), ("categoryId", Cafes.ToString()));
        var ruleId = await App.WithDbAsync(db => db.CategoryRules.Where(r => r.UserId == owner.Id).Select(r => r.Id).SingleAsync());

        Assert.Equal((Supermarkets, (Guid?)null), await CategoryAsync(strangersTransaction.Id));
        Assert.Empty((await stranger.Client.GetAsync("/Rules")).Document.QuerySelectorAll("[data-rule]"));
        var change = await stranger.Client.PostAsync("/Rules?handler=ChangeCategory", ("ruleId", ruleId.ToString()), ("categoryId", Other.ToString()));
        Assert.Equal("Правило не знайдено.", (await stranger.Client.FollowAsync(change)).ErrorMessage);
        var delete = await stranger.Client.PostAsync("/Rules?handler=Delete", ("ruleId", ruleId.ToString()));
        Assert.Equal("Правило не знайдено.", (await stranger.Client.FollowAsync(delete)).ErrorMessage);
        var fromTransaction = await stranger.Client.PostAsync("/Transactions?handler=CreateRuleFromTransaction", ("transactionId", Guid.NewGuid().ToString()));
        Assert.Equal("Транзакцію не знайдено.", (await stranger.Client.FollowAsync(fromTransaction)).ErrorMessage);

        Assert.Equal(Cafes, await App.WithDbAsync(db => db.CategoryRules.Where(r => r.Id == ruleId).Select(r => r.CategoryId).SingleAsync()));
    }

    private DateTimeOffset Now => App.Time.GetUtcNow();

    private async Task<(Guid CategoryId, Guid? RuleId)> CategoryAsync(Guid transactionId)
    {
        var transaction = await TransactionAsync(transactionId);
        return (transaction.CategoryId, transaction.CategoryRuleId);
    }

    [Fact]
    public async Task The_form_counts_the_operations_a_rule_would_take()
    {
        var user = await SignUpAsync();
        var stranger = await SignUpAsync();
        var chosenByHand = NewTransaction(user.Id, Supermarkets, -10m, "АТБ");
        chosenByHand.IsManuallyCategorized = true;
        await AddTransactionsAsync(
            NewTransaction(user.Id, Supermarkets, -80m, "АТБ"),
            NewTransaction(user.Id, Supermarkets, -40m, "АТБ-Маркет"),
            NewTransaction(user.Id, Transfers, -300m, "Переказ", counterName: "Атб Логістик"),
            chosenByHand,
            NewTransaction(stranger.Id, Supermarkets, -5m, "АТБ"));

        Assert.Equal("Підходить операцій: 3.", await PreviewAsync(user, "атб", "Contains"));
        Assert.Equal("Підходить операцій: 1.", await PreviewAsync(user, "АТБ", "Equals"));
        Assert.Equal("Підходить операцій: 0. Правило спрацює для нових.", await PreviewAsync(user, "novus", "Contains"));
        Assert.Equal("Для умови «містить» потрібно щонайменше 2 літери чи цифри.", await PreviewAsync(user, "а", "Contains"));
        Assert.Equal("", await PreviewAsync(user, "  ", "Contains"));
    }

    private static async Task<string> PreviewAsync(TestUser user, string text, string match)
    {
        var part = await user.Client.GetAsHtmxAsync($"/Rules?handler=Preview&text={Uri.EscapeDataString(text)}&match={match}");
        return string.Join(' ', part.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
