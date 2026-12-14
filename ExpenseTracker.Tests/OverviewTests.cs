using System.Net;
using System.Text.Json;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web;
using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Transactions;

namespace ExpenseTracker.Tests;

public sealed class OverviewTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Fact]
    public async Task Refunds_lower_the_spending_of_their_category_and_are_not_income()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Supermarkets, -1000m, "Сільпо", TimeSpan.FromDays(2)),
            NewTransaction(user.Id, Supermarkets, 400m, "Сільпо"),
            NewTransaction(user.Id, Cafes, -200m, "Lavazza"),
            NewTransaction(user.Id, Transfers, -300m, "Переказ на картку"),
            NewTransaction(user.Id, Income, 5000m, "Зарплата"));

        var overview = await OverviewAsync(user, AllTime());

        Assert.Equal(new Totals(1100m, 5000m, 400m), overview.Totals);
        Assert.Equal(
            [("Супермаркети", 600m, 400m), ("Перекази", 300m, 0m), ("Кафе й ресторани", 200m, 0m)],
            overview.Expenses.Select(c => (c.Category.Name, c.Amount, c.Refunds)));
        Assert.Equal([("Надходження", 5000m)], overview.Income.Select(c => (c.Category.Name, c.Amount)));
        // Merchants are shops and services: transfers are not among them.
        Assert.Equal([("Сільпо", 600m, 2), ("Lavazza", 200m, 1)], overview.Merchants.Select(m => (m.Name, m.Amount, m.Count)));
    }

    [Fact]
    public async Task Groups_add_up_their_categories_and_keywords_and_may_overlap()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Supermarkets, -100m, "АТБ"),
            NewTransaction(user.Id, Cafes, -60m, "Lavazza"),
            NewTransaction(user.Id, Cafes, -40m, "Пузата хата"),
            NewTransaction(user.Id, Transfers, 250m, "Переказ", counterName: "Lavazza Ukraine"));
        await user.Client.PostAsync("/Groups?handler=Create", ("name", "Їжа"), ("categoryIds", Supermarkets.ToString()), ("categoryIds", Cafes.ToString()));
        await user.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("keywords", "lavazza"));

        var overview = await OverviewAsync(user, AllTime());

        var groups = overview.Groups.ToDictionary(g => g.Group.Name, g => g.Totals);
        Assert.Equal(new Totals(200m, 0m), groups["Їжа"]);
        Assert.Equal(new Totals(60m, 250m), groups["Кава"]);
    }

    [Fact]
    public async Task The_overview_compares_with_the_same_days_before()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Cafes, -30m, "Зараз", TimeSpan.FromDays(3)),
            NewTransaction(user.Id, Income, 100m, "Зараз", TimeSpan.FromDays(4)),
            NewTransaction(user.Id, Cafes, -50m, "Раніше", TimeSpan.FromDays(14)),
            NewTransaction(user.Id, Cafes, -999m, "Ще раніше", TimeSpan.FromDays(30)));
        var from = Today.AddDays(-9);

        var overview = await OverviewAsync(user, Period.Between(from, Today, Today));
        var page = await user.Client.GetAsync($"/?period=custom&from={Period.Iso(from)}&to={Period.Iso(Today)}");

        Assert.Equal((Today.AddDays(-19), Today.AddDays(-10)), (overview.Previous?.From, overview.Previous?.To));
        Assert.Equal(new Totals(30m, 100m), overview.Totals);
        Assert.Equal(new Totals(50m, 0m), overview.PreviousTotals);
        var expenses = page.Document.QuerySelector("[data-kpi=expenses] [data-change]")!;
        Assert.Contains("40,0%", expenses.TextContent);
        Assert.Contains("було 50,00 грн", expenses.TextContent);
        Assert.Equal("good", expenses.GetAttribute("data-tone"));
        // The balance went from −50 to +70.
        var balance = page.Document.QuerySelector("[data-kpi=balance] [data-change]")!.TextContent;
        Assert.Contains("↑", balance);
        Assert.Contains("120,00 грн", balance);
        Assert.Contains("було −50,00 грн", balance);
    }

    [Fact]
    public async Task Months_are_counted_by_the_Kyiv_clock()
    {
        var user = await SignUpAsync();
        var month = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-2);
        var midnight = Kyiv.StartOf(month);
        var now = App.Time.GetUtcNow();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Cafes, -10m, "До півночі", now - midnight.AddMinutes(-30)),
            NewTransaction(user.Id, Cafes, -20m, "Після півночі", now - midnight.AddMinutes(30)),
            NewTransaction(user.Id, Income, 70m, "Зарплата", now - midnight.AddHours(2)));

        var overview = await OverviewAsync(user, Period.ForMonth(month.Year, month.Month, Today));

        Assert.Equal(new Totals(20m, 70m), overview.Totals);
        Assert.Equal(
            [(month.AddMonths(-1), new Totals(10m, 0m)), (month, new Totals(20m, 70m))],
            overview.Months.Select(m => (m.Month, m.Totals)));
    }

    [Fact]
    public async Task All_history_is_there_and_months_go_back_a_year_at_most()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Cafes, -10m, "Давно", TimeSpan.FromDays(600)),
            NewTransaction(user.Id, Cafes, -20m, "Нещодавно", TimeSpan.FromHours(1)));

        var all = await OverviewAsync(user, AllTime());
        var year = await OverviewAsync(user, Period.Parse(Period.TwelveMonths, null, null, Today, Period.ThisMonth));

        Assert.Equal(30m, all.Totals.Expenses);
        Assert.Equal(20m, year.Totals.Expenses);
        Assert.Equal(Kyiv.DateOf(App.Time.GetUtcNow() - TimeSpan.FromDays(600)), all.FirstDay);
        Assert.Null(all.Previous);
        Assert.Equal(TransactionService.TrendMonths, all.Months.Count);
        Assert.Equal(new DateOnly(Today.Year, Today.Month, 1), all.Months[^1].Month);
    }

    [Fact]
    public async Task The_page_shows_this_month_by_default_and_keeps_the_period_in_its_links()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(
            NewTransaction(user.Id, Cafes, -42m, "Цього місяця", TimeSpan.Zero),
            NewTransaction(user.Id, Cafes, -58m, "Два місяці тому", TimeSpan.FromDays(62)));

        var page = await user.Client.GetAsync("/");
        var all = await user.Client.GetAsync("/?period=all");
        var unknown = await user.Client.GetAsync("/?period=someday");

        Assert.Equal(Display.MonthName(new DateOnly(Today.Year, Today.Month, 1)), page.Document.QuerySelector("[data-period-title]")?.TextContent);
        Assert.Equal("42,00 грн", Kpi(page, "expenses"));
        Assert.Equal("Увесь час", all.Document.QuerySelector("[data-period-title]")?.TextContent);
        Assert.Equal("100,00 грн", Kpi(all, "expenses"));
        Assert.Equal((HttpStatusCode.OK, Period.ThisMonth), (unknown.Status, unknown.Document.QuerySelector("[data-period]")?.GetAttribute("data-period")));

        var toCafes = $"/Transactions?period=all&categoryId={Cafes}";
        Assert.Equal(toCafes, all.Document.QuerySelector("[data-section=expenses] [data-ranked-row] a")?.GetAttribute("href"));
        Assert.Contains(all.Document.QuerySelectorAll("#sidebar a"), a => a.GetAttribute("href") == toCafes);

        using var trend = JsonDocument.Parse(all.Document.QuerySelector("#trend-data")!.TextContent);
        Assert.Equal("/?period=this-month", trend.RootElement.GetProperty("urls").EnumerateArray().Last().GetString());
    }

    [Fact]
    public async Task Months_link_to_their_neighbours_but_not_to_the_future()
    {
        var user = await SignUpAsync();

        var thisMonth = await user.Client.GetAsync("/");
        var lastMonth = await user.Client.GetAsync("/?period=last-month");

        var twoMonthsAgo = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-2);
        Assert.Equal(["/?period=last-month"], Arrows(thisMonth));
        Assert.Equal([$"/?period={twoMonthsAgo:yyyy-MM}", "/?period=this-month"], Arrows(lastMonth));
        Assert.Contains("Операцій ще немає", thisMonth.Document.QuerySelector("[data-empty]")?.TextContent);
    }

    private async Task<Overview> OverviewAsync(TestUser user, Period period)
    {
        var groups = await App.WithServiceAsync<GroupService, IReadOnlyList<GroupItem>>(s => s.ListAsync(user.Id));
        return await App.WithServiceAsync<TransactionService, Overview>(s => s.GetOverviewAsync(user.Id, period, groups));
    }

    private static string? Kpi(PageResult page, string key) =>
        page.Document.QuerySelector($"[data-kpi={key}] [data-value]")?.TextContent;

    private static List<string?> Arrows(PageResult page) =>
        page.Document.QuerySelectorAll("[data-period] a[aria-label]").Select(a => a.GetAttribute("href")).ToList();
}
