using System.Net;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class CategoryTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Fact]
    public async Task A_custom_category_groups_built_in_ones()
    {
        var user = await SignUpAsync();

        var result = await user.Client.PostAsync("/?handler=CreateCategory",
            ("name", "Їжа"), ("baseCategoryIds", Cafes.ToString()), ("baseCategoryIds", Supermarkets.ToString()));

        Assert.Equal("/", result.RedirectPath);
        Assert.Equal("Категорію створено.", (await user.Client.FollowAsync(result)).SuccessMessage);
        var categoryId = await CategoryIdAsync(user.Id, "Їжа");
        Assert.Equal(new[] { Cafes, Supermarkets }.Order(), (await BaseIdsAsync(categoryId)).Order());
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000001")]
    [InlineData("custom")]
    public async Task An_invalid_base_category_saves_nothing(string baseCategory)
    {
        var user = await SignUpAsync();
        var baseId = baseCategory;
        if (baseCategory == "custom")
        {
            await user.Client.PostAsync("/?handler=CreateCategory", ("name", "Своя"));
            baseId = (await CategoryIdAsync(user.Id, "Своя")).ToString();
        }

        var result = await user.Client.PostAsync("/?handler=CreateCategory", ("name", "Нова"), ("baseCategoryIds", baseId));

        Assert.Equal("Вибрано недійсну базову категорію.", (await user.Client.FollowAsync(result)).ErrorMessage);
        Assert.False(await App.WithDbAsync(db => db.Categories.AnyAsync(c => c.UserId == user.Id && c.Name == "Нова")));
    }

    [Fact]
    public async Task Names_are_unique_per_user_regardless_of_case()
    {
        var user = await SignUpAsync();
        var other = await SignUpAsync();
        await user.Client.PostAsync("/?handler=CreateCategory", ("name", "Кава"));

        var duplicate = await user.Client.PostAsync("/?handler=CreateCategory", ("name", "  кава "));
        var otherUser = await other.Client.PostAsync("/?handler=CreateCategory", ("name", "Кава"));

        Assert.Equal("Категорія з такою назвою вже існує.", (await user.Client.FollowAsync(duplicate)).ErrorMessage);
        Assert.Equal("Категорію створено.", (await other.Client.FollowAsync(otherUser)).SuccessMessage);
    }

    [Fact]
    public async Task Editing_replaces_the_name_and_the_base_categories()
    {
        var user = await SignUpAsync();
        await user.Client.PostAsync("/?handler=CreateCategory", ("name", "Кава"), ("baseCategoryIds", Cafes.ToString()));
        var categoryId = await CategoryIdAsync(user.Id, "Кава");

        var result = await user.Client.PostAsync($"/?categoryId={categoryId}&handler=EditCategory",
            ("editCategoryId", categoryId.ToString()), ("name", "Магазини"), ("baseCategoryIds", Supermarkets.ToString()));

        Assert.Equal($"/?categoryId={categoryId}", result.RedirectPath);
        Assert.Equal("Магазини", await App.WithDbAsync(db => db.Categories.Where(c => c.Id == categoryId).Select(c => c.Name).SingleAsync()));
        Assert.Equal([Supermarkets], await BaseIdsAsync(categoryId));
    }

    [Fact]
    public async Task Deleting_the_category_in_view_keeps_transactions_and_returns_to_the_overview()
    {
        var user = await SignUpAsync();
        await AddTransactionsAsync(NewTransaction(user.Id, Cafes, -50m));
        await user.Client.PostAsync("/?handler=CreateCategory", ("name", "Кава"), ("baseCategoryIds", Cafes.ToString()));
        var categoryId = await CategoryIdAsync(user.Id, "Кава");

        var result = await user.Client.PostAsync($"/?categoryId={categoryId}&handler=DeleteCategory", ("deleteCategoryId", categoryId.ToString()));

        Assert.Equal("/", result.RedirectPath);
        Assert.False(await App.WithDbAsync(db => db.Categories.AnyAsync(c => c.Id == categoryId)));
        Assert.Equal(1, await App.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == user.Id)));
    }

    [Fact]
    public async Task Built_in_categories_cannot_be_changed()
    {
        var user = await SignUpAsync();

        var edit = await user.Client.PostAsync("/?handler=EditCategory", ("editCategoryId", Cafes.ToString()), ("name", "Інша назва"));
        Assert.Equal("Базові категорії змінювати не можна.", (await user.Client.FollowAsync(edit)).ErrorMessage);

        var delete = await user.Client.PostAsync("/?handler=DeleteCategory", ("deleteCategoryId", Cafes.ToString()));
        Assert.Equal("Базові категорії видаляти не можна.", (await user.Client.FollowAsync(delete)).ErrorMessage);
    }

    [Fact]
    public async Task Another_users_category_does_not_exist_for_you()
    {
        var owner = await SignUpAsync();
        var stranger = await SignUpAsync();
        await owner.Client.PostAsync("/?handler=CreateCategory", ("name", "Приватна"), ("baseCategoryIds", Cafes.ToString()));
        var categoryId = await CategoryIdAsync(owner.Id, "Приватна");

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Client.GetAsync($"/?categoryId={categoryId}")).Status);
        Assert.DoesNotContain("Приватна", (await stranger.Client.GetAsync("/")).Text);

        await stranger.Client.GetAsync("/Account/Settings");
        var edit = await stranger.Client.PostAsync("/?handler=EditCategory", ("editCategoryId", categoryId.ToString()), ("name", "Зламано"));
        Assert.Equal("Категорію не знайдено.", (await stranger.Client.FollowAsync(edit)).ErrorMessage);
        var delete = await stranger.Client.PostAsync("/?handler=DeleteCategory", ("deleteCategoryId", categoryId.ToString()));
        Assert.Equal("Категорію не знайдено.", (await stranger.Client.FollowAsync(delete)).ErrorMessage);

        Assert.Equal("Приватна", await App.WithDbAsync(db => db.Categories.Where(c => c.Id == categoryId).Select(c => c.Name).SingleAsync()));
    }

    private Task<List<Guid>> BaseIdsAsync(Guid categoryId) =>
        App.WithDbAsync(db => db.CategoryRelationships
            .Where(l => l.CustomCategoryId == categoryId)
            .Select(l => l.BaseCategoryId)
            .ToListAsync());
}
