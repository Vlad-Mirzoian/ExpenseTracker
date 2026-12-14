using System.Net;
using ExpenseTracker.Data;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class TransactionTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Fact]
    public async Task A_category_lists_its_transactions()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Cafes, -60m, "Lavazza"),
            NewTransaction(user.Id, Supermarkets, -80m, "АТБ"),
            NewTransaction(user.Id, BuiltInCategories.Other, -10m, "Інша покупка"));

        var page = await user.Client.GetAsync($"/Transactions?categoryId={Cafes}");

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(["Lavazza"], Descriptions(page));
    }

    [Fact]
    public async Task Pages_show_the_newest_first_and_clamp_the_page_number()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(Enumerable.Range(1, 30)
            .Select(i => NewTransaction(user.Id, Supermarkets, -i, $"АТБ {i}", TimeSpan.FromHours(i)))
            .ToArray());

        var first = await user.Client.GetAsync($"/Transactions?categoryId={Supermarkets}");
        var second = await user.Client.GetAsync($"/Transactions?categoryId={Supermarkets}&pageNumber=2");
        var beyond = await user.Client.GetAsync($"/Transactions?categoryId={Supermarkets}&pageNumber=99");

        Assert.Equal(Enumerable.Range(1, 25).Select(i => $"АТБ {i}"), Descriptions(first));
        Assert.Equal(Enumerable.Range(26, 5).Select(i => $"АТБ {i}"), Descriptions(second));
        Assert.Contains("Сторінка 2 з 2", beyond.Text);
    }

    [Fact]
    public async Task Changing_the_category_marks_it_manual_and_keeps_the_view()
    {
        var user = await SignUpAsync();
        var transactions = Enumerable.Range(1, 30)
            .Select(i => NewTransaction(user.Id, Supermarkets, -i, $"АТБ {i}", TimeSpan.FromHours(i)))
            .ToArray();
        await AddTransactionsAsync(transactions);
        var oldest = transactions[^1];

        await user.Client.GetAsync($"/Transactions?categoryId={Supermarkets}&q=атб&pageNumber=2");
        var result = await user.Client.PostAsync($"/Transactions?categoryId={Supermarkets}&q=атб&pageNumber=2&handler=ChangeTransactionCategory",
            ("transactionId", oldest.Id.ToString()), ("newCategoryId", Cafes.ToString()));

        Assert.Equal($"/Transactions?period=all&q=%D0%B0%D1%82%D0%B1&categoryId={Supermarkets}&pageNumber=2", result.RedirectPath);
        Assert.Equal("Категорію транзакції змінено.", (await user.Client.FollowAsync(result)).SuccessMessage);
        var saved = await App.WithDbAsync(db => db.Transactions.SingleAsync(t => t.Id == oldest.Id));
        Assert.Equal(Cafes, saved.CategoryId);
        Assert.True(saved.IsManuallyCategorized);
    }

    [Fact]
    public async Task A_category_chosen_by_hand_can_be_given_back_to_the_rules()
    {
        var user = await SignUpAsync();
        var transaction = NewTransaction(user.Id, Supermarkets, -40m, "АТБ");
        await AddTransactionsAsync(transaction);
        await user.Client.PostAsync($"/Transactions?categoryId={Supermarkets}&handler=ChangeTransactionCategory",
            ("transactionId", transaction.Id.ToString()), ("newCategoryId", Cafes.ToString()));
        Assert.Equal("змінено вручну", (await user.Client.GetAsync($"/Transactions?categoryId={Cafes}")).Document.QuerySelector("[data-mark=manual]")?.TextContent);

        var result = await user.Client.PostAsync($"/Transactions?categoryId={Cafes}&handler=ResetTransactionCategory", ("transactionId", transaction.Id.ToString()));

        Assert.Equal("Категорію визначено автоматично.", (await user.Client.FollowAsync(result)).SuccessMessage);
        var saved = await TransactionAsync(transaction.Id);
        Assert.Equal((Supermarkets, false), (saved.CategoryId, saved.IsManuallyCategorized));
    }

    [Fact]
    public async Task With_htmx_a_new_category_comes_back_in_the_list_with_a_message()
    {
        var user = await SignUpAsync();
        var changed = NewTransaction(user.Id, Supermarkets, -80m, "АТБ");
        await AddTransactionsAsync(changed, NewTransaction(user.Id, Supermarkets, -40m, "АТБ", TimeSpan.FromDays(2)));
        await user.Client.GetAsync("/Transactions?period=all");

        var part = await user.Client.PostAsHtmxAsync("/Transactions?period=all&handler=ChangeTransactionCategory",
            ("transactionId", changed.Id.ToString()), ("newCategoryId", Cafes.ToString()));

        // No redirect: the list as it is now, the message for a toast, the offer of a rule in the row.
        Assert.Equal(HttpStatusCode.OK, part.Status);
        Assert.Equal(("Категорію транзакції змінено.", false), part.Toast);
        var row = part.Document.GetElementById($"transaction-{changed.Id}")!;
        Assert.Equal(Cafes.ToString(), row.QuerySelector("select option[selected]")?.GetAttribute("value"));
        Assert.NotNull(row.QuerySelector("[data-mark=manual]"));
        Assert.Single(part.Document.QuerySelectorAll("[data-rule-suggestion]"));
        Assert.NotNull(row.QuerySelector("[data-rule-suggestion]"));
        // The toast speaks; the count of results is not read out again.
        Assert.Null(part.Document.QuerySelector("[hx-swap-oob='innerHTML:#results-status']"));
        Assert.Null((await user.Client.GetAsync("/Transactions?period=all")).SuccessMessage);
    }

    [Fact]
    public async Task With_htmx_an_operation_moved_out_of_the_filtered_category_leaves_the_list()
    {
        var user = await SignUpAsync();
        var changed = NewTransaction(user.Id, Supermarkets, -80m, "АТБ");
        await AddTransactionsAsync(changed, NewTransaction(user.Id, Supermarkets, -40m, "АТБ", TimeSpan.FromDays(2)));
        await user.Client.GetAsync($"/Transactions?period=all&categoryId={Supermarkets}");

        var part = await user.Client.PostAsHtmxAsync($"/Transactions?period=all&categoryId={Supermarkets}&handler=ChangeTransactionCategory",
            ("transactionId", changed.Id.ToString()), ("newCategoryId", Cafes.ToString()));

        Assert.Null(part.Document.GetElementById($"transaction-{changed.Id}"));
        Assert.Equal("1", part.Document.QuerySelector("[data-summary] [data-count]")?.TextContent);
        // The offer stays, above the list.
        var offer = part.Document.QuerySelector("[data-rule-suggestion]");
        Assert.NotNull(offer);
        Assert.Null(offer.Closest("[data-transaction]"));
    }

    [Fact]
    public async Task With_htmx_a_change_under_a_group_deleted_meanwhile_goes_to_the_operations_of_the_period()
    {
        var user = await SignUpAsync();
        var transaction = NewTransaction(user.Id, Cafes, -60m, "Lavazza");
        await AddTransactionsAsync(transaction);
        await user.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("categoryIds", Cafes.ToString()));
        var groupId = await GroupIdAsync(user.Id, "Кава");
        await user.Client.GetAsync($"/Transactions?period=all&groupId={groupId}");
        await user.Client.PostAsync("/Groups?handler=Delete", ("deleteGroupId", groupId.ToString()));

        var part = await user.Client.PostAsHtmxAsync($"/Transactions?period=all&groupId={groupId}&handler=ChangeTransactionCategory",
            ("transactionId", transaction.Id.ToString()), ("newCategoryId", Supermarkets.ToString()));

        Assert.Equal(HttpStatusCode.OK, part.Status);
        Assert.Equal("/Transactions?period=all", part.Htmx["HX-Redirect"]);
        Assert.Equal(Supermarkets, (await TransactionAsync(transaction.Id)).CategoryId);
        Assert.Equal("Категорію транзакції змінено.", (await user.Client.GetAsync("/Transactions?period=all")).SuccessMessage);
    }

    [Fact]
    public async Task With_htmx_a_failed_change_says_why()
    {
        var owner = await SignUpAsync();
        var stranger = await SignUpAsync();
        var transaction = NewTransaction(owner.Id, Cafes, -60m);
        await AddTransactionsAsync(transaction);
        await stranger.Client.GetAsync("/Transactions");

        var part = await stranger.Client.PostAsHtmxAsync("/Transactions?handler=ChangeTransactionCategory",
            ("transactionId", transaction.Id.ToString()), ("newCategoryId", Supermarkets.ToString()));

        Assert.Equal(("Транзакцію не знайдено.", true), part.Toast);
        Assert.Equal(Cafes, (await TransactionAsync(transaction.Id)).CategoryId);
    }

    [Fact]
    public async Task Only_your_transactions_and_only_existing_categories()
    {
        var owner = await SignUpAsync();
        var stranger = await SignUpAsync();
        var transaction = NewTransaction(owner.Id, Cafes, -60m);
        await AddTransactionsAsync(transaction);
        await owner.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("categoryIds", Cafes.ToString()));
        var groupId = await GroupIdAsync(owner.Id, "Кава");

        var foreign = await stranger.Client.PostAsync("/Transactions?handler=ChangeTransactionCategory",
            ("transactionId", transaction.Id.ToString()), ("newCategoryId", Supermarkets.ToString()));
        var toGroup = await owner.Client.PostAsync("/Transactions?handler=ChangeTransactionCategory",
            ("transactionId", transaction.Id.ToString()), ("newCategoryId", groupId.ToString()));

        Assert.Equal("Транзакцію не знайдено.", (await stranger.Client.FollowAsync(foreign)).ErrorMessage);
        Assert.Equal("Вибрано недійсну категорію.", (await owner.Client.FollowAsync(toGroup)).ErrorMessage);
        Assert.Equal(Cafes, await App.WithDbAsync(db => db.Transactions.Where(t => t.Id == transaction.Id).Select(t => t.CategoryId).SingleAsync()));
        Assert.DoesNotContain("Покупка", (await stranger.Client.GetAsync($"/Transactions?categoryId={Cafes}")).Text);
    }

    [Fact]
    public async Task Filters_find_operations_by_text_direction_amount_and_account()
    {
        var user = await SignUpAsync(bank: b => b.AddCard(type: "white"));
        var whiteCard = await App.WithDbAsync(db => db.BankAccounts
            .Where(a => a.UserId == user.Id && a.Id != user.CardId && a.IncludeInStats)
            .Select(a => a.Id)
            .SingleAsync());
        var onWhiteCard = NewTransaction(user.Id, Cafes, -45m, "Aroma Kava", TimeSpan.FromHours(5));
        onWhiteCard.AccountId = whiteCard;
        await AddTransactionsAsync(
            NewTransaction(user.Id, Supermarkets, -120m, "АТБ-Маркет", TimeSpan.FromHours(1)),
            NewTransaction(user.Id, Supermarkets, -80m, "Сільпо", TimeSpan.FromHours(2)),
            NewTransaction(user.Id, Transfers, 500m, "Переказ", TimeSpan.FromHours(3), counterName: "Олена Петренко"),
            NewTransaction(user.Id, BuiltInCategories.ForMcc(4899).Id, -300m, "Netflix", TimeSpan.FromHours(4)),
            onWhiteCard);

        async Task<List<string>> Find(string query) => Descriptions(await user.Client.GetAsync("/Transactions?" + query));

        Assert.Equal(["АТБ-Маркет"], await Find("q=атб маркет"));
        Assert.Equal(["Переказ"], await Find("q=ОЛЕНА"));
        Assert.Equal(["Переказ"], await Find("direction=in"));
        Assert.Equal(["АТБ-Маркет", "Netflix"], await Find("direction=out&minAmount=100&maxAmount=400"));
        Assert.Equal(["АТБ-Маркет", "Netflix"], await Find("minAmount=400&maxAmount=100&direction=out"));
        Assert.Equal(["Переказ", "Netflix", "АТБ-Маркет", "Сільпо", "Aroma Kava"], await Find("sort=largest"));
        Assert.Equal(["Aroma Kava", "Netflix", "Переказ", "Сільпо", "АТБ-Маркет"], await Find("sort=oldest"));
        Assert.Equal(["Aroma Kava"], await Find($"accountId={whiteCard}"));
        Assert.Equal(5, (await Find($"accountId={Guid.NewGuid()}")).Count);
    }

    [Fact]
    public async Task The_list_shows_all_history_unless_a_period_is_chosen()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Cafes, -10m, "Сьогодні", TimeSpan.Zero),
            NewTransaction(user.Id, Cafes, -20m, "Тиждень тому", TimeSpan.FromDays(7)),
            NewTransaction(user.Id, Cafes, -30m, "Давно", TimeSpan.FromDays(500)));
        var from = Period.Iso(Today.AddDays(-10));
        var to = Period.Iso(Today.AddDays(-3));

        var all = await user.Client.GetAsync("/Transactions");
        var range = await user.Client.GetAsync($"/Transactions?period=custom&from={from}&to={to}");
        var datesWithoutKey = await user.Client.GetAsync($"/Transactions?from={from}&to={to}");

        Assert.Equal(["Сьогодні", "Тиждень тому", "Давно"], Descriptions(all));
        Assert.Equal(["Тиждень тому"], Descriptions(range));
        Assert.Equal(["Тиждень тому"], Descriptions(datesWithoutKey));
        Assert.Equal("1", range.Document.QuerySelector("[data-summary] [data-count]")?.TextContent);
        Assert.Equal("20,00 грн", range.Document.QuerySelector("[data-total=expenses]")!.TextContent);
    }

    [Fact]
    public async Task Htmx_gets_only_the_results_and_the_address_keeps_the_filters()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(NewTransaction(user.Id, Supermarkets, -40m, "АТБ"), NewTransaction(user.Id, Cafes, -10m, "Lavazza"));

        var whole = await user.Client.GetAsync("/Transactions?q=атб");
        var part = await user.Client.GetAsHtmxAsync("/Transactions?period=this-month&q=атб");

        Assert.NotNull(whole.Document.QuerySelector("#transaction-filters"));
        Assert.Null(whole.Document.QuerySelector("#sidebar[hx-swap-oob]"));
        Assert.Null(part.Document.QuerySelector("#transaction-filters"));
        Assert.Equal(["АТБ"], Descriptions(part));
        Assert.Contains("HX-Request", part.Vary);
        Assert.Contains("HX-Request", whole.Vary);
        Assert.Equal("Знайдено операцій: 1.", part.Document.QuerySelector("[hx-swap-oob^='innerHTML:#results-status']")?.TextContent);
        Assert.Equal("атб", whole.Document.QuerySelector("#transaction-filters input[name=q]")?.GetAttribute("value"));

        // What lies outside the results follows the period chosen there.
        Assert.Equal("Знайдені операції · Трекер витрат", part.Document.Title);
        Assert.Equal("true", part.Document.QuerySelector("#sidebar")?.GetAttribute("hx-swap-oob"));
        Assert.Contains(part.Document.QuerySelectorAll("#sidebar a"), a => a.GetAttribute("href") == "/?period=this-month");
        var reset = part.Document.QuerySelector("#reset-filters");
        Assert.Equal(("true", "/Transactions?period=this-month"), (reset?.GetAttribute("hx-swap-oob"), reset?.GetAttribute("href")));
    }

    [Fact]
    public async Task A_merchant_opens_its_own_operations_and_nothing_similar()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Supermarkets, -100m, "АТБ"),
            NewTransaction(user.Id, Supermarkets, -50m, "атб!"),
            NewTransaction(user.Id, Supermarkets, -70m, "АТБ Маркет"),
            NewTransaction(user.Id, Transfers, 30m, "Переказ", counterName: "АТБ"),
            NewTransaction(user.Id, Cafes, -20m, ""));

        var overview = await user.Client.GetAsync("/?period=all");
        var rows = overview.Document.QuerySelectorAll("[data-section=merchants] [data-ranked-row]").ToList();
        var atb = rows.Single(r => r.QuerySelector("[title]")!.TextContent is "АТБ" or "атб!");
        var link = atb.QuerySelector("a")?.GetAttribute("href");
        var page = await user.Client.GetAsync(link!);

        Assert.Equal("/Transactions?period=all&merchant=%D0%B0%D1%82%D0%B1", link);
        // Operations without a description are no merchant to open.
        Assert.Null(rows.Single(r => r.TextContent.Contains("Без опису")).QuerySelector("a"));
        Assert.Equal(["АТБ", "атб!"], Descriptions(page).Order(StringComparer.Ordinal));
        Assert.Equal("150,00 грн", page.Document.QuerySelector("[data-total=expenses]")?.TextContent);
        Assert.Equal("/Transactions?period=all", page.Document.QuerySelector("[data-merchant] a")?.GetAttribute("href"));
        // Other filters keep the merchant.
        Assert.Equal("атб", page.Document.QuerySelector("#transaction-filters input[name=merchant]")?.GetAttribute("value"));
        Assert.Null(page.Document.QuerySelector("[data-section=merchants]"));
    }

    [Fact]
    public async Task A_category_shows_where_its_money_went_and_its_months()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Supermarkets, -100m, "АТБ"),
            NewTransaction(user.Id, Supermarkets, -50m, "атб!"),
            NewTransaction(user.Id, Supermarkets, 20m, "АТБ"),
            NewTransaction(user.Id, Supermarkets, -70m, "Сільпо"),
            NewTransaction(user.Id, Cafes, -500m, "Lavazza"));

        var page = await user.Client.GetAsync($"/Transactions?categoryId={Supermarkets}");

        var merchants = page.Document.QuerySelectorAll("[data-section=merchants] [data-ranked-row]").ToList();
        Assert.Equal(2, merchants.Count);
        // «АТБ», «атб!» and the refund are one merchant: 100 + 50 − 20.
        Assert.Equal("атб", merchants[0].QuerySelector("[title]")!.TextContent.ToLowerInvariant().TrimEnd('!'));
        Assert.Contains("130,00 грн", merchants[0].TextContent);
        Assert.Equal("Сільпо", merchants[1].QuerySelector("[title]")!.TextContent);
        Assert.NotNull(page.Document.QuerySelector("[data-section=months] canvas[data-chart=trend]"));
        Assert.Equal("200,00 грн", page.Document.QuerySelector("[data-total=expenses]")!.TextContent);
        // The refund is not income: there is none here, so neither the summary nor the chart shows it.
        Assert.Null(page.Document.QuerySelector("[data-total=income]"));
        Assert.StartsWith("Витрати за місяцями", page.Document.QuerySelector("[data-section=months] p")!.TextContent);
        Assert.Null((await user.Client.GetAsync("/Transactions")).Document.QuerySelector("[data-section=merchants]"));
    }

    private static List<string> Descriptions(PageResult page) =>
        page.Document.QuerySelectorAll("[data-description]").Select(p => p.TextContent.Trim()).ToList();
}
