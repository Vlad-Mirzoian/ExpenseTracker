using System.Net;
using ExpenseTracker.Data;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Transactions;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class TransactionTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Fact]
    public async Task The_overview_sums_the_last_12_months_by_category_and_group()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Supermarkets, -100m),
            NewTransaction(user.Id, Supermarkets, -50m),
            NewTransaction(user.Id, Cafes, -50m),
            NewTransaction(user.Id, Income, 1000m),
            NewTransaction(user.Id, Cafes, -999m, age: TimeSpan.FromDays(400)));
        await user.Client.PostAsync("/?handler=CreateGroup",
            ("name", "Їжа"), ("categoryIds", Cafes.ToString()), ("categoryIds", Supermarkets.ToString()));

        var groups = await App.WithServiceAsync<GroupService, IReadOnlyList<GroupItem>>(s => s.ListAsync(user.Id));
        var overview = await App.WithServiceAsync<TransactionService, Overview>(s => s.GetOverviewAsync(user.Id, groups));

        Assert.Equal(200m, overview.TotalExpenses);
        Assert.Equal(1000m, overview.TotalIncome);
        Assert.Equal(
            [("Супермаркети", 150m, 75d), ("Кафе й ресторани", 50m, 25d)],
            overview.ExpensesByCategory.Select(c => (c.Name, c.Total, c.Percentage)));
        Assert.Equal([("Надходження", 1000m)], overview.IncomeByCategory.Select(c => (c.Name, c.Total)));
        Assert.Equal([("Їжа", 200m, 100d)], overview.ExpensesByGroup.Select(c => (c.Name, c.Total, c.Percentage)));
        Assert.Empty(overview.IncomeByGroup);
    }

    [Fact]
    public async Task A_category_lists_its_transactions()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Cafes, -60m, "Lavazza"),
            NewTransaction(user.Id, Supermarkets, -80m, "АТБ"),
            NewTransaction(user.Id, BuiltInCategories.Other, -10m, "Інша покупка"));

        var page = await user.Client.GetAsync($"/?categoryId={Cafes}");

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Equal(["Lavazza"], Descriptions(page));
    }

    [Fact]
    public async Task Pages_show_the_newest_first_and_clamp_the_page_number()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(Enumerable.Range(1, 20)
            .Select(i => NewTransaction(user.Id, Supermarkets, -i, $"АТБ {i}", TimeSpan.FromHours(i)))
            .ToArray());

        var first = await user.Client.GetAsync($"/?categoryId={Supermarkets}");
        var second = await user.Client.GetAsync($"/?categoryId={Supermarkets}&pageNumber=2");
        var beyond = await user.Client.GetAsync($"/?categoryId={Supermarkets}&pageNumber=99");

        Assert.Equal(Enumerable.Range(1, 15).Select(i => $"АТБ {i}"), Descriptions(first));
        Assert.Equal(Enumerable.Range(16, 5).Select(i => $"АТБ {i}"), Descriptions(second));
        Assert.Contains("Сторінка 2 з 2", beyond.Text);
    }

    [Fact]
    public async Task Changing_the_category_marks_it_manual_and_keeps_the_view()
    {
        var user = await SignUpAsync();
        var transactions = Enumerable.Range(1, 20)
            .Select(i => NewTransaction(user.Id, Supermarkets, -i, $"АТБ {i}", TimeSpan.FromHours(i)))
            .ToArray();
        await AddTransactionsAsync(transactions);
        var oldest = transactions[^1];

        await user.Client.GetAsync($"/?categoryId={Supermarkets}&pageNumber=2");
        var result = await user.Client.PostAsync($"/?categoryId={Supermarkets}&pageNumber=2&handler=ChangeTransactionCategory",
            ("transactionId", oldest.Id.ToString()), ("newCategoryId", Cafes.ToString()));

        Assert.Equal($"/?categoryId={Supermarkets}&pageNumber=2", result.RedirectPath);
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
        await user.Client.PostAsync($"/?categoryId={Supermarkets}&handler=ChangeTransactionCategory",
            ("transactionId", transaction.Id.ToString()), ("newCategoryId", Cafes.ToString()));
        Assert.Equal("змінено вручну", (await user.Client.GetAsync($"/?categoryId={Cafes}")).Document.QuerySelector("[data-mark=manual]")?.TextContent);

        var result = await user.Client.PostAsync($"/?categoryId={Cafes}&handler=ResetTransactionCategory", ("transactionId", transaction.Id.ToString()));

        Assert.Equal("Категорію визначено автоматично.", (await user.Client.FollowAsync(result)).SuccessMessage);
        var saved = await TransactionAsync(transaction.Id);
        Assert.Equal((Supermarkets, false), (saved.CategoryId, saved.IsManuallyCategorized));
    }

    [Fact]
    public async Task Only_your_transactions_and_only_existing_categories()
    {
        var owner = await SignUpAsync();
        var stranger = await SignUpAsync();
        var transaction = NewTransaction(owner.Id, Cafes, -60m);
        await AddTransactionsAsync(transaction);
        await owner.Client.PostAsync("/?handler=CreateGroup", ("name", "Кава"), ("categoryIds", Cafes.ToString()));
        var groupId = await GroupIdAsync(owner.Id, "Кава");

        var foreign = await stranger.Client.PostAsync("/?handler=ChangeTransactionCategory",
            ("transactionId", transaction.Id.ToString()), ("newCategoryId", Supermarkets.ToString()));
        var toGroup = await owner.Client.PostAsync("/?handler=ChangeTransactionCategory",
            ("transactionId", transaction.Id.ToString()), ("newCategoryId", groupId.ToString()));

        Assert.Equal("Транзакцію не знайдено.", (await stranger.Client.FollowAsync(foreign)).ErrorMessage);
        Assert.Equal("Вибрано недійсну категорію.", (await owner.Client.FollowAsync(toGroup)).ErrorMessage);
        Assert.Equal(Cafes, await App.WithDbAsync(db => db.Transactions.Where(t => t.Id == transaction.Id).Select(t => t.CategoryId).SingleAsync()));
        Assert.DoesNotContain("Покупка", (await stranger.Client.GetAsync($"/?categoryId={Cafes}")).Text);
    }

    private static List<string> Descriptions(PageResult page) =>
        page.Document.QuerySelectorAll("main li p.font-medium").Select(p => p.TextContent.Trim()).ToList();
}
