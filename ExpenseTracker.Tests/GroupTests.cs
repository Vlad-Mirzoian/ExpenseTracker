using System.Net;
using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Groups;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class GroupTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Fact]
    public async Task A_group_gathers_categories_and_operations_with_its_keywords()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Cafes, -60m, "Lavazza"),
            NewTransaction(user.Id, Supermarkets, -80m, "АТБ"),
            NewTransaction(user.Id, BuiltInCategories.ForMcc(4121).Id, -150m, "UKLON *Trip"),
            NewTransaction(user.Id, Transfers, -300m, "Переказ", counterName: "Uklon Driver"),
            NewTransaction(user.Id, Other, -10m, "Інша покупка"));

        var result = await user.Client.PostAsync("/Groups?handler=Create",
            ("name", "Їжа й таксі"), ("categoryIds", Cafes.ToString()), ("keywords", "  Uklon \r\n uklon,АТБ"));

        Assert.Equal("/", result.RedirectPath);
        Assert.Equal("Групу створено.", (await user.Client.FollowAsync(result)).SuccessMessage);
        var groupId = await GroupIdAsync(user.Id, "Їжа й таксі");
        var saved = await App.WithDbAsync(db => db.Groups.Include(g => g.Categories).SingleAsync(g => g.Id == groupId));
        Assert.Equal(["uklon", "атб"], saved.Keywords);
        Assert.Equal([Cafes], saved.Categories.Select(c => c.CategoryId));

        var page = await user.Client.GetAsync($"/Transactions?groupId={groupId}");
        Assert.Equal(new[] { "Переказ", "UKLON *Trip", "АТБ", "Lavazza" }.Order(StringComparer.Ordinal), Descriptions(page).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000001", "", "Вибрано недійсну категорію.")]
    [InlineData("", "", "Виберіть хоча б одну категорію або додайте ключове слово.")]
    [InlineData("", "a", "Ключове слово «a» закоротке: потрібно щонайменше 2 літери чи цифри.")]
    [InlineData("", "!!!", "Ключове слово «!!!» закоротке: потрібно щонайменше 2 літери чи цифри.")]
    public async Task An_invalid_group_saves_nothing(string categoryId, string keywords, string error)
    {
        var user = await SignUpAsync();

        List<(string, string)> fields = [("name", "Нова"), ("keywords", keywords)];
        if (categoryId.Length > 0)
        {
            fields.Add(("categoryIds", categoryId));
        }

        var result = await user.Client.PostAsync("/Groups?handler=Create", [.. fields]);

        Assert.Equal(error, (await user.Client.FollowAsync(result)).ErrorMessage);
        Assert.False(await App.WithDbAsync(db => db.Groups.AnyAsync(g => g.UserId == user.Id)));
    }

    [Fact]
    public async Task At_most_twenty_keywords()
    {
        var user = await SignUpAsync();
        var keywords = string.Join('\n', Enumerable.Range(1, Group.MaxKeywords + 1).Select(i => $"слово{i}"));

        var result = await user.Client.PostAsync("/Groups?handler=Create", ("name", "Багато"), ("keywords", keywords));

        Assert.Equal("Ключових слів може бути щонайбільше 20.", (await user.Client.FollowAsync(result)).ErrorMessage);
    }

    [Fact]
    public async Task Names_are_unique_per_user_regardless_of_case()
    {
        var user = await SignUpAsync();
        var other = await SignUpAsync();
        await user.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("categoryIds", Cafes.ToString()));

        var duplicate = await user.Client.PostAsync("/Groups?handler=Create", ("name", "  КАВА "), ("categoryIds", Cafes.ToString()));
        var otherUser = await other.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("categoryIds", Cafes.ToString()));

        Assert.Equal("Група з такою назвою вже існує.", (await user.Client.FollowAsync(duplicate)).ErrorMessage);
        Assert.Equal("Групу створено.", (await other.Client.FollowAsync(otherUser)).SuccessMessage);
    }

    [Fact]
    public async Task Editing_replaces_the_name_categories_and_keywords()
    {
        var user = await SignUpAsync();
        await user.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("categoryIds", Cafes.ToString()), ("keywords", "lavazza"));
        var groupId = await GroupIdAsync(user.Id, "Кава");

        var result = await user.Client.PostAsync("/Groups?handler=Edit",
            ("editGroupId", groupId.ToString()), ("name", "Магазини"), ("categoryIds", Supermarkets.ToString()), ("keywords", "rozetka"),
            ("returnUrl", $"/Transactions?period=3m&groupId={groupId}"));

        Assert.Equal($"/Transactions?period=3m&groupId={groupId}", result.RedirectPath);
        var saved = await App.WithDbAsync(db => db.Groups.Include(g => g.Categories).SingleAsync(g => g.Id == groupId));
        Assert.Equal(("Магазини", "магазини"), (saved.Name, saved.NameKey));
        Assert.Equal([Supermarkets], saved.Categories.Select(c => c.CategoryId));
        Assert.Equal(["rozetka"], saved.Keywords);
    }

    [Fact]
    public async Task Deleting_the_group_in_view_keeps_transactions_and_returns_to_the_overview()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(NewTransaction(user.Id, Cafes, -50m));
        await user.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("categoryIds", Cafes.ToString()));
        var groupId = await GroupIdAsync(user.Id, "Кава");

        var result = await user.Client.PostAsync("/Groups?handler=Delete",
            ("deleteGroupId", groupId.ToString()), ("returnUrl", $"/Transactions?groupId={groupId}&pageNumber=2"));

        Assert.Equal("/", result.RedirectPath);
        Assert.False(await App.WithDbAsync(db => db.Groups.AnyAsync(g => g.Id == groupId)));
        Assert.Equal(1, await App.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == user.Id)));
    }

    [Theory]
    [InlineData("/Transactions?period=all&q=lavazza", "/Transactions?period=all&q=lavazza")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("//evil.example/", "/")]
    [InlineData("/\\evil.example/", "/")]
    [InlineData("", "/")]
    public async Task After_a_change_you_come_back_only_to_a_page_of_the_app(string returnUrl, string expected)
    {
        var user = await SignUpAsync();
        await user.Client.GetAsync("/");

        var result = await user.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("categoryIds", Cafes.ToString()), ("returnUrl", returnUrl));

        Assert.Equal(expected, result.RedirectPath);
    }

    [Fact]
    public async Task Another_users_group_does_not_exist_for_you()
    {
        var owner = await SignUpAsync();
        var stranger = await SignUpAsync();
        await owner.Client.PostAsync("/Groups?handler=Create", ("name", "Приватна"), ("categoryIds", Cafes.ToString()));
        var groupId = await GroupIdAsync(owner.Id, "Приватна");

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/Transactions?groupId={groupId}")).Status);
        Assert.DoesNotContain("Приватна", (await stranger.Client.GetAsync("/")).Text);

        await stranger.Client.GetAsync("/Account/Settings");
        var edit = await stranger.Client.PostAsync("/Groups?handler=Edit",
            ("editGroupId", groupId.ToString()), ("name", "Зламано"), ("categoryIds", Cafes.ToString()));
        Assert.Equal("Групу не знайдено.", (await stranger.Client.FollowAsync(edit)).ErrorMessage);
        var delete = await stranger.Client.PostAsync("/Groups?handler=Delete", ("deleteGroupId", groupId.ToString()));
        Assert.Equal("Групу не знайдено.", (await stranger.Client.FollowAsync(delete)).ErrorMessage);

        Assert.Equal("Приватна", await App.WithDbAsync(db => db.Groups.Where(g => g.Id == groupId).Select(g => g.Name).SingleAsync()));
    }

    /// <summary>
    /// Group membership is decided twice: by the database (lists and totals) and in memory (the
    /// group badges of an operation). Both must agree on every kind of text.
    /// </summary>
    [Fact]
    public async Task The_database_and_the_page_agree_on_group_membership()
    {
        var user = await SignUpAsync();
        string[] descriptions =
        [
            "АТБ-Маркет", "атб маркет", "Сільпо", "UKLON *Trip 123", "Bolt.eu", "Аптека «Доброго дня»", "Ⅻ Café",
            "ŁÓDŹ", "Кава з собою", "кавасакі", "WOG", "Pay*Glovo", "Rozetka.ua", "", "Здоров’я", "Здоров'я",
        ];
        Guid[] categories = [Cafes, Supermarkets, Transfers, Other];
        var transactions = descriptions
            .Select((d, i) => NewTransaction(user.Id, categories[i % categories.Length], -(i + 1), d, counterName: i % 3 == 0 ? "ФОП Кавун" : null))
            .ToArray();
        await AddTransactionsAsync(transactions);

        GroupItem[] groups =
        [
            new(Guid.NewGuid(), "Кава", [Cafes], ["кава"]),
            new(Guid.NewGuid(), "Магазини", [], ["атб маркет", "сільпо", "rozetka ua"]),
            new(Guid.NewGuid(), "Таксі", [Transfers], ["uklon", "bolt eu"]),
            new(Guid.NewGuid(), "Інше", [Other, Supermarkets], []),
            new(Guid.NewGuid(), "Апостроф", [], ["здоров я", "łódź", "xii cafe"]),
        ];
        foreach (var group in groups)
        {
            var inDatabase = await App.WithDbAsync(db => db.Transactions
                .Where(t => t.UserId == user.Id)
                .Where(group.Filter())
                .Select(t => t.Id)
                .ToListAsync());
            var inMemory = transactions.Where(t => group.Matches(t.CategoryId, t.SearchText)).Select(t => t.Id);

            Assert.Equal(inMemory.Order(), inDatabase.Order());
            Assert.NotEmpty(inDatabase);
        }
    }

    private static List<string> Descriptions(PageResult page) =>
        page.Document.QuerySelectorAll("[data-description]").Select(p => p.TextContent.Trim()).ToList();

    [Fact]
    public async Task The_dialog_counts_the_operations_a_group_would_have()
    {
        var user = await SignUpAsync();
        var stranger = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Cafes, -60m, "Lavazza"),
            NewTransaction(user.Id, Cafes, -50m, "Aroma Kava", TimeSpan.FromDays(400)),
            NewTransaction(user.Id, Transfers, -300m, "Переказ", counterName: "Uklon Driver"),
            NewTransaction(user.Id, Supermarkets, -80m, "АТБ"),
            NewTransaction(stranger.Id, Cafes, -5m, "Lavazza"));

        Assert.Equal("До групи потрапить операцій за весь час: 3.", await PreviewAsync(user, $"categoryIds={Cafes}&keywords=Uklon"));
        Assert.Equal("До групи потрапить операцій за весь час: 0. Нові потраплять, щойно з’являться.", await PreviewAsync(user, "keywords=novus"));
        Assert.Equal("Ключове слово «a» закоротке: потрібно щонайменше 2 літери чи цифри.", await PreviewAsync(user, "keywords=a"));
        Assert.Equal("", await PreviewAsync(user, "keywords="));
    }

    private static async Task<string> PreviewAsync(TestUser user, string query)
    {
        var part = await user.Client.GetAsHtmxAsync($"/Groups?handler=Preview&{query}");
        return string.Join(' ', part.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
