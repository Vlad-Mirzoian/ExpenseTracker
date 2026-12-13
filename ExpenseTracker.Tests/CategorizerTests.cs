using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Services.Categorization;

namespace ExpenseTracker.Tests;

public sealed class CategorizerTests
{
    private static readonly DateTimeOffset Earlier = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("АТБ-Маркет", "атб маркет")]
    [InlineData("  АТБ   Маркет!! ", "атб маркет")]
    [InlineData("UKLON *Trip #123", "uklon trip 123")]
    [InlineData("Здоров’я", "здоров я")]
    [InlineData("Здоров'я", "здоров я")]
    [InlineData("Ⅻ Ｃａｆé", "xii café")]
    [InlineData("Café", "café")]
    [InlineData("ŁÓDŹ", "łódź")]
    [InlineData("Ґанок ЇЖАК", "ґанок їжак")]
    [InlineData("☕\uFE0F 🍰", "")]
    [InlineData("Кава ☕\uFE0F", "кава")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Normalize_keeps_only_lower_case_words(string? text, string expected) =>
        Assert.Equal(expected, MerchantText.Normalize(text));

    [Fact]
    public void Search_text_has_the_description_and_the_counterparty() =>
        Assert.Equal("переказ олена к", MerchantText.SearchText("Переказ", "Олена К."));

    [Fact]
    public void Every_MCC_code_belongs_to_one_category()
    {
        var codes = BuiltInCategories.All
            .SelectMany(c => c.MccCodes.Concat(c.MccRanges.SelectMany(r => Enumerable.Range(r.From, r.To - r.From + 1))))
            .ToList();

        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, code => Assert.InRange(code, 1, 9999));
        Assert.Equal(BuiltInCategories.All.Count, BuiltInCategories.All.Select(c => c.Id).Distinct().Count());
        Assert.Equal(BuiltInCategories.All.Count, BuiltInCategories.All.Select(c => c.Name).Distinct().Count());
        Assert.All(BuiltInCategories.All, c => Assert.InRange(c.Name.Length, 1, Category.NameMaxLength));
    }

    [Theory]
    [InlineData(5411, "Супермаркети")]
    [InlineData(5814, "Кафе й ресторани")]
    [InlineData(4121, "Транспорт")]
    [InlineData(5542, "Авто й АЗС")]
    [InlineData(4215, "Доставка й пошта")]
    [InlineData(5912, "Здоров’я")]
    [InlineData(4814, "Зв’язок та інтернет")]
    [InlineData(4899, "Підписки й цифрові сервіси")]
    [InlineData(3256, "Подорожі")]
    [InlineData(3750, "Подорожі")]
    [InlineData(6011, "Готівка")]
    [InlineData(4829, "Перекази")]
    [InlineData(8999, "Інше")]
    [InlineData(null, "Інше")]
    public void Spending_goes_to_the_category_of_its_MCC_code(int? mcc, string category) =>
        Assert.Equal(category, Name(Categorizer.WithoutRules.Categorize("x", "x", mcc, -100m)));

    [Theory]
    [InlineData(4829, "Надходження")]
    [InlineData(6011, "Надходження")]
    [InlineData(null, "Надходження")]
    [InlineData(8999, "Надходження")]
    [InlineData(5732, "Електроніка й техніка")]
    public void Money_in_is_income_unless_a_shop_returns_it(int? mcc, string category) =>
        Assert.Equal(category, Name(Categorizer.WithoutRules.Categorize("x", "x", mcc, 100m)));

    [Fact]
    public void Equals_beats_contains_and_the_longer_contains_beats_the_shorter()
    {
        var equals = Rule(RuleMatch.Equals, "атб маркет", BuiltInCategories.Cafes);
        var shortContains = Rule(RuleMatch.Contains, "атб", BuiltInCategories.Transfers);
        var longContains = Rule(RuleMatch.Contains, "атб мар", BuiltInCategories.Other);
        var categorizer = new Categorizer([shortContains, longContains, equals]);

        Assert.Equal(new Categorization(BuiltInCategories.Cafes, equals.Id), categorizer.Categorize("атб маркет", "атб маркет", 5411, -1));
        Assert.Equal(new Categorization(BuiltInCategories.Other, longContains.Id), categorizer.Categorize("атб маркет 2", "атб маркет 2", 5411, -1));
        Assert.Equal(new Categorization(BuiltInCategories.Transfers, shortContains.Id), categorizer.Categorize("атб", "атб", 5411, -1));
        Assert.Equal(new Categorization(BuiltInCategories.Supermarkets, null), categorizer.Categorize("сільпо", "сільпо", 5411, -1));
    }

    [Fact]
    public void Of_two_equally_long_patterns_the_older_rule_wins()
    {
        var older = Rule(RuleMatch.Contains, "кава", BuiltInCategories.Cafes, Earlier);
        var newer = Rule(RuleMatch.Contains, "чайк", BuiltInCategories.Other, Earlier.AddDays(1));

        var result = new Categorizer([newer, older]).Categorize("чайка кава", "чайка кава", null, -1);

        Assert.Equal(older.Id, result.RuleId);
    }

    [Fact]
    public void Contains_also_looks_at_the_counterparty()
    {
        var rule = Rule(RuleMatch.Contains, "олена", BuiltInCategories.Cafes);

        var result = new Categorizer([rule]).Categorize("переказ", MerchantText.SearchText("Переказ", "Олена К."), 4829, -300);

        Assert.Equal(new Categorization(BuiltInCategories.Cafes, rule.Id), result);
    }

    private static RuleDefinition Rule(RuleMatch match, string pattern, Guid categoryId, DateTimeOffset? createdAt = null) =>
        new(Guid.NewGuid(), match, pattern, categoryId, createdAt ?? Earlier);

    private static string Name(Categorization result) => BuiltInCategories.Find(result.CategoryId)!.Name;
}
