using System.Globalization;
using System.Text;
using ExpenseTracker.Data;
using ExpenseTracker.Web.Services.Groups;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.Net.Http.Headers;

namespace ExpenseTracker.Web.Services.Transactions;

/// <summary>
/// Operations as CSV for a spreadsheet set to Ukrainian: UTF-8 with a BOM, so that Excel reads the
/// Cyrillic; «;» between the fields and a decimal comma; times in Kyiv.
/// </summary>
public static class TransactionCsv
{
    public const string ContentType = "text/csv; charset=utf-8";

    private static readonly string[] Header =
    [
        "Дата", "Рахунок", "Опис", "Сума", "Валюта рахунку", "Сума операції", "Валюта операції",
        "Категорія", "Групи", "MCC", "Коментар", "Отримувач", "Очікує проведення",
    ];

    private static readonly NumberFormatInfo DecimalComma = new() { NumberDecimalSeparator = ",", NegativeSign = "-" };

    // A spreadsheet runs a cell that starts with one of these as a formula. The comment and the
    // counterparty of a transfer are written by whoever sent the money.
    private static readonly char[] FormulaStarts = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>Sends the operations as a file to download, named <paramref name="fileName"/>.</summary>
    /// <param name="groups">The user's groups, for the «Групи» column.</param>
    public static Task SendAsync(
        HttpResponse response, string fileName, IAsyncEnumerable<ExportRow> rows, IReadOnlyList<GroupItem> groups,
        CancellationToken cancellationToken)
    {
        response.ContentType = ContentType;
        response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = fileName }.ToString();
        response.Headers.CacheControl = "no-store";
        return WriteAsync(response.Body, rows, groups, cancellationToken);
    }

    /// <param name="groups">The user's groups, for the «Групи» column.</param>
    public static async Task WriteAsync(
        Stream stream, IAsyncEnumerable<ExportRow> rows, IReadOnlyList<GroupItem> groups, CancellationToken cancellationToken)
    {
        await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), 16 * 1024, leaveOpen: true)
        {
            NewLine = "\r\n",
        };
        await WriteLineAsync(writer, Header);
        await foreach (var row in rows.WithCancellation(cancellationToken))
        {
            await WriteLineAsync(writer,
            [
                Kyiv.ToLocal(row.Date).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                Text(row.AccountTitle),
                Text(row.Description),
                Number(row.Amount),
                MonobankAccountMapper.CurrencyName(row.AccountCurrencyCode),
                Number(row.OperationAmount),
                MonobankAccountMapper.CurrencyName(row.OperationCurrencyCode),
                BuiltInCategories.Find(row.CategoryId)?.Name ?? string.Empty,
                Text(string.Join(", ", groups.Where(g => g.Matches(row.CategoryId, row.SearchText)).Select(g => g.Name))),
                row.MccCode?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                Text(row.Comment),
                Text(row.CounterName),
                row.Hold ? "так" : string.Empty,
            ]);
        }
    }

    private static async Task WriteLineAsync(StreamWriter writer, IEnumerable<string> fields)
    {
        await writer.WriteAsync(string.Join(';', fields.Select(Quote)));
        await writer.WriteLineAsync();
    }

    private static string Number(decimal amount) => amount.ToString("0.00", DecimalComma);

    /// <summary>Text as it is, except that it cannot start a formula: then it gets an apostrophe in front.</summary>
    private static string Text(string? value) =>
        string.IsNullOrEmpty(value) ? string.Empty
        : FormulaStarts.Contains(value[0]) ? "'" + value
        : value;

    private static string Quote(string field) =>
        field.AsSpan().IndexOfAny(";\"\r\n") >= 0 ? "\"" + field.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : field;
}
