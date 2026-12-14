using System.Net;
using System.Text;
using ExpenseTracker.Data;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class ExportTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Fact]
    public async Task The_list_downloads_as_CSV_for_a_Ukrainian_spreadsheet()
    {
        var user = await SignUpAsync();
        var stranger = await SignUpAsync();
        var coffee = NewTransaction(user.Id, Cafes, -60.5m, "Lavazza; \"центр\"");
        coffee.Comment = "=HYPERLINK(\"http://example.com\")";
        var salary = NewTransaction(user.Id, Income, 1000m, "Зарплата", counterName: "-ТОВ Роги", age: TimeSpan.FromDays(2));
        await AddTransactionsAsync(coffee, salary, NewTransaction(user.Id, Supermarkets, -100m, "АТБ", age: TimeSpan.FromDays(3)),
            NewTransaction(stranger.Id, Cafes, -10m, "Чужа кава"));
        await user.Client.GetAsync("/Groups");
        await user.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("categoryIds", Cafes.ToString()));

        var (status, headers, body) = await user.Client.DownloadAsync("/Transactions?handler=Export");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("text/csv", headers.ContentType?.MediaType);
        Assert.Equal("attachment", headers.ContentDisposition?.DispositionType);
        Assert.Equal($"operations-until-{Web.Period.Iso(Today)}.csv", headers.ContentDisposition?.FileName);
        Assert.Equal([0xEF, 0xBB, 0xBF], body[..3]);
        var rows = Parse(body);
        Assert.Equal(["Дата", "Рахунок", "Опис", "Сума", "Валюта рахунку", "Сума операції", "Валюта операції",
            "Категорія", "Групи", "MCC", "Коментар", "Отримувач", "Очікує проведення"], rows[0]);
        Assert.Equal(["Lavazza; \"центр\"", "Зарплата", "АТБ"], rows.Skip(1).Select(r => r[2]));

        var account = await App.WithDbAsync(db => db.BankAccounts.Where(a => a.Id == user.CardId).Select(a => a.Title).SingleAsync());
        Assert.Equal([
            Web.Kyiv.ToLocal(coffee.Date).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
            account, "Lavazza; \"центр\"", "-60,50", "UAH", "-60,50", "UAH", BuiltInCategories.Find(Cafes)!.Name, "Кава",
            coffee.MccCode!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "'=HYPERLINK(\"http://example.com\")", "", "",
        ], rows[1]);
        Assert.Equal(("1000,00", "", "'-ТОВ Роги"), (rows[2][3], rows[2][8], rows[2][11]));

        // The filters of the list apply, and the link on the list keeps them.
        var list = await user.Client.GetAsync($"/Transactions?period=all&categoryId={Cafes}");
        var link = list.Document.QuerySelector("[data-export]")?.GetAttribute("href");
        Assert.NotNull(link);
        Assert.Equal(["Lavazza; \"центр\""], Parse((await user.Client.DownloadAsync(link)).Body).Skip(1).Select(r => r[2]));
        Assert.Equal(HttpStatusCode.NotFound, (await user.Client.DownloadAsync($"/Transactions?handler=Export&groupId={Guid.NewGuid()}")).Status);
    }

    [Fact]
    public async Task Settings_download_every_operation_also_those_the_lists_leave_out()
    {
        var user = await SignUpAsync();
        var stranger = await SignUpAsync();
        await AddTransactionsAsync(NewTransaction(user.Id, Cafes, -60m, "Lavazza"), NewTransaction(stranger.Id, Cafes, -10m, "Чужа кава"));
        // The card stops being counted: the lists no longer show its operations.
        await App.WithDbAsync(db => db.BankAccounts.Where(a => a.Id == user.CardId)
            .ExecuteUpdateAsync(a => a.SetProperty(x => x.IncludeInStats, false)));

        var settings = await user.Client.GetAsync("/Account/Settings");
        var link = settings.Document.QuerySelector("[aria-labelledby=danger-title] a[download]")?.GetAttribute("href");
        Assert.Equal("/Account/Settings?handler=Export", link);
        var (status, headers, body) = await user.Client.DownloadAsync(link!);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal($"operations-all-{Web.Period.Iso(Today)}.csv", headers.ContentDisposition?.FileName);
        Assert.Equal(["Lavazza"], Parse(body).Skip(1).Select(r => r[2]));
        Assert.Empty(Parse((await user.Client.DownloadAsync("/Transactions?handler=Export")).Body).Skip(1));
    }

    /// <summary>RFC 4180 with «;»: fields in quotes may hold «;», quotes (doubled) and line breaks.</summary>
    private static List<string[]> Parse(byte[] body)
    {
        var text = new UTF8Encoding(false).GetString(body).TrimStart('\uFEFF');
        Assert.EndsWith("\r\n", text);
        var rows = new List<string[]>();
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    field.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c == ';')
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\r' && text[i + 1] == '\n')
            {
                fields.Add(field.ToString());
                field.Clear();
                rows.Add([.. fields]);
                fields.Clear();
                i++;
            }
            else
            {
                field.Append(c);
            }
        }
        return rows;
    }
}
