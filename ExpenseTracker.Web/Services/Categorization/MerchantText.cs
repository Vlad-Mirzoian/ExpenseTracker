using System.Globalization;
using System.Text;

namespace ExpenseTracker.Web.Services.Categorization;

/// <summary>
/// Brings descriptions, rule patterns and group keywords to one form, so that «АТБ-Маркет»,
/// «атб маркет» and «АТБ  Маркет!» match: compatibility-normalized (NFKC), lower case, and every
/// run of characters other than letters and digits turned into one space.
/// </summary>
public static class MerchantText
{
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var separated = false;
        foreach (var rune in text.Normalize(NormalizationForm.FormKC).EnumerateRunes())
        {
            // A mark belongs to the letter before it (e.g. an accent NFKC cannot compose); after
            // anything else, e.g. the emoji variation selector, it is dropped.
            var isWordPart = Rune.IsLetterOrDigit(rune) || (IsMark(rune) && !separated && builder.Length > 0);
            if (!isWordPart)
            {
                separated = true;
                continue;
            }
            if (separated && builder.Length > 0)
            {
                builder.Append(' ');
            }
            separated = false;
            builder.Append(Rune.ToLowerInvariant(rune).ToString());
        }
        return builder.ToString();
    }

    /// <summary>What rules «contains» and group keywords look in: the description and the counterparty.</summary>
    public static string SearchText(string? description, string? counterName) =>
        Normalize(string.IsNullOrWhiteSpace(counterName) ? description : $"{description} {counterName}");

    private static bool IsMark(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark;
}
