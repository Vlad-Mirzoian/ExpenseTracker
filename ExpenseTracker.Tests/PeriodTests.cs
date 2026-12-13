using ExpenseTracker.Web;

namespace ExpenseTracker.Tests;

/// <summary>Periods and their titles, on a fixed day: 13 December 2026.</summary>
public sealed class PeriodTests
{
    private static readonly DateOnly Today = new(2026, 12, 13);

    [Theory]
    [InlineData("this-month", "this-month", "2026-12-01", "2026-12-13")]
    [InlineData("last-month", "last-month", "2026-11-01", "2026-11-30")]
    [InlineData("3m", "3m", "2026-10-01", "2026-12-13")]
    [InlineData("12m", "12m", "2026-01-01", "2026-12-13")]
    [InlineData("year", "year", "2026-01-01", "2026-12-13")]
    [InlineData("all", "all", null, "2026-12-13")]
    [InlineData("2026-10", "2026-10", "2026-10-01", "2026-10-31")]
    [InlineData("2026-12", "this-month", "2026-12-01", "2026-12-13")]
    [InlineData("2026-11", "last-month", "2026-11-01", "2026-11-30")]
    [InlineData(" LAST-MONTH ", "last-month", "2026-11-01", "2026-11-30")]
    [InlineData(null, "this-month", "2026-12-01", "2026-12-13")]
    [InlineData("2026-13", "this-month", "2026-12-01", "2026-12-13")]
    [InlineData("1999-12", "this-month", "2026-12-01", "2026-12-13")]
    [InlineData("next-week", "this-month", "2026-12-01", "2026-12-13")]
    public void Presets_and_months_give_Kyiv_days(string? key, string expectedKey, string? from, string to)
    {
        var period = Period.Parse(key, null, null, Today, Period.ThisMonth);

        Assert.Equal((expectedKey, Day(from), DateOnly.Parse(to)), (period.Key, period.From, period.To));
    }

    [Fact]
    public void An_unknown_key_gives_the_default_of_the_page()
    {
        Assert.Equal(Period.AllTime, Period.Parse("tomorrow", null, null, Today, Period.AllTime).Key);
    }

    [Fact]
    public void Own_dates_are_put_in_order_and_may_be_open_ended()
    {
        var swapped = Period.Parse(Period.Custom, new DateOnly(2026, 12, 10), new DateOnly(2026, 11, 20), Today, Period.ThisMonth);
        var withoutKey = Period.Parse(null, new DateOnly(2026, 12, 1), null, Today, Period.ThisMonth);
        var withoutStart = Period.Parse(Period.Custom, null, new DateOnly(2026, 6, 30), Today, Period.ThisMonth);
        var outOfRange = Period.Parse(Period.Custom, new DateOnly(1990, 1, 1), new DateOnly(2200, 1, 1), Today, Period.ThisMonth);

        Assert.Equal((Period.Custom, Day("2026-11-20"), new DateOnly(2026, 12, 10)), (swapped.Key, swapped.From, swapped.To));
        Assert.Equal((Period.Custom, Day("2026-12-01"), Today), (withoutKey.Key, withoutKey.From, withoutKey.To));
        Assert.Equal((null, new DateOnly(2026, 6, 30)), (withoutStart.From, withoutStart.To));
        Assert.Equal((null, Today), (outOfRange.From, outOfRange.To));
    }

    [Theory]
    [InlineData("this-month", "2026-11-01", "2026-11-13")]
    [InlineData("last-month", "2026-10-01", "2026-10-31")]
    [InlineData("2026-03", "2026-02-01", "2026-02-28")]
    [InlineData("3m", "2026-07-01", "2026-09-13")]
    [InlineData("12m", "2025-01-01", "2025-12-13")]
    [InlineData("year", "2025-01-01", "2025-12-13")]
    public void A_period_compares_with_the_same_days_before(string key, string from, string to)
    {
        var previous = Period.Parse(key, null, null, Today, Period.ThisMonth).Previous();

        Assert.Equal((Day(from), DateOnly.Parse(to)), (previous?.From, previous?.To));
    }

    [Fact]
    public void Own_dates_compare_with_as_many_days_right_before_and_all_time_with_nothing()
    {
        var tenDays = Period.Between(new DateOnly(2026, 12, 4), Today, Today).Previous();
        // The 30th of March is not the end of a month: it compares with February up to the 28th.
        var endOfMarch = Period.Parse(Period.ThisMonth, null, null, new DateOnly(2026, 3, 30), Period.ThisMonth).Previous();

        Assert.Equal((Day("2026-11-24"), new DateOnly(2026, 12, 3)), (tenDays?.From, tenDays?.To));
        Assert.Equal((Day("2026-02-01"), new DateOnly(2026, 2, 28)), (endOfMarch?.From, endOfMarch?.To));
        Assert.Null(Period.Parse(Period.AllTime, null, null, Today, Period.ThisMonth).Previous());
    }

    [Fact]
    public void Bounds_follow_the_Kyiv_clock_in_winter_and_summer()
    {
        // Summer time starts on 29 March 2026 and ends on 25 October 2026.
        var march = Period.Parse("2026-03", null, null, Today, Period.ThisMonth);
        var october = Period.Parse("2026-10", null, null, Today, Period.ThisMonth);

        Assert.Equal(DateTimeOffset.Parse("2026-02-28T22:00:00Z"), march.Start);
        Assert.Equal(DateTimeOffset.Parse("2026-03-31T21:00:00Z"), march.End);
        Assert.Equal(DateTimeOffset.Parse("2026-09-30T21:00:00Z"), october.Start);
        Assert.Equal(DateTimeOffset.Parse("2026-10-31T22:00:00Z"), october.End);
        Assert.Null(Period.Parse(Period.AllTime, null, null, Today, Period.ThisMonth).Start);
    }

    [Fact]
    public void Neighbour_months_and_query_parameters()
    {
        var thisMonth = Period.Parse(Period.ThisMonth, null, null, Today, Period.ThisMonth);
        var october = Period.Parse("2026-10", null, null, Today, Period.ThisMonth);
        var custom = Period.Between(new DateOnly(2026, 12, 4), Today, Today);

        Assert.Equal(Period.LastMonth, thisMonth.MonthAway(-1, Today)?.Key);
        Assert.Equal(Period.LastMonth, october.MonthAway(1, Today)?.Key);
        Assert.Equal("2026-09", october.MonthAway(-1, Today)?.Key);
        Assert.Null(custom.MonthAway(-1, Today));
        Assert.Equal(new Dictionary<string, string> { ["period"] = "2026-10" }, october.RouteValues);
        Assert.Equal(
            new Dictionary<string, string> { ["period"] = "custom", ["from"] = "2026-12-04", ["to"] = "2026-12-13" },
            custom.RouteValues);
    }

    [Theory]
    [InlineData("2026-12-13", "2026-12-13", "13 грудня 2026")]
    [InlineData("2026-12-01", "2026-12-13", "1–13 грудня 2026")]
    [InlineData("2026-10-01", "2026-12-13", "1 жовтня – 13 грудня 2026")]
    [InlineData("2025-01-01", "2026-12-13", "1 січня 2025 – 13 грудня 2026")]
    [InlineData("2025-01-01", "2025-12-31", "2025 рік")]
    [InlineData(null, "2026-12-13", "до 13 грудня 2026")]
    public void Dates_read_as_words(string? from, string to, string expected)
    {
        Assert.Equal(expected, Display.Range(Day(from), DateOnly.Parse(to)));
    }

    [Theory]
    [InlineData("this-month", "Грудень 2026")]
    [InlineData("2026-03", "Березень 2026")]
    [InlineData("all", "Увесь час")]
    [InlineData("3m", "1 жовтня – 13 грудня 2026")]
    public void Titles_name_a_month_or_give_the_dates(string key, string expected)
    {
        Assert.Equal(expected, Display.PeriodTitle(Period.Parse(key, null, null, Today, Period.ThisMonth)));
    }

    private static DateOnly? Day(string? value) => value is null ? null : DateOnly.Parse(value);
}
