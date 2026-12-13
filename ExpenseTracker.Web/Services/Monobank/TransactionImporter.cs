using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Services.Categorization;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Web.Services.Monobank;

public sealed record ImportResult(int Added, int Updated);

/// <summary>
/// Adds statement items to an account and updates the known ones: a hold becomes final and may
/// change its amount or description. Operations are categorized with the user's rules; a category
/// chosen by hand is kept. Does not save: call <see cref="RecheckRulesAsync"/> after saving.
/// </summary>
public sealed class TransactionImporter(AppDbContext db, CategorizationService categorization)
{
    /// <summary>The revision of the rules each user's operations were categorized with since the last recheck.</summary>
    private readonly Dictionary<Guid, int> rulesRevisions = [];

    public async Task<ImportResult> ImportAsync(
        BankAccount account, IReadOnlyCollection<MonobankStatementItem> items, CancellationToken cancellationToken = default)
    {
        var valid = items
            .Where(i => !string.IsNullOrEmpty(i.Id) && i.Id.Length <= Transaction.ExternalIdMaxLength)
            .DistinctBy(i => i.Id)
            .ToList();
        if (valid.Count == 0)
        {
            return new ImportResult(0, 0);
        }

        var ids = valid.Select(i => i.Id).ToList();
        var known = await db.Transactions
            .Where(t => t.AccountId == account.Id && ids.Contains(t.ExternalId))
            .ToDictionaryAsync(t => t.ExternalId, StringComparer.Ordinal, cancellationToken);
        // Added in this unit of work but not saved yet (e.g. two webhook events for one operation).
        foreach (var pending in db.Transactions.Local.Where(t => t.AccountId == account.Id))
        {
            known.TryAdd(pending.ExternalId, pending);
        }
        var (categorizer, revision) = await categorization.LoadAsync(account.UserId, cancellationToken);
        rulesRevisions.TryAdd(account.UserId, revision);

        int added = 0, updated = 0;
        foreach (var item in valid)
        {
            if (known.TryGetValue(item.Id, out var transaction))
            {
                if (Apply(transaction, item, categorizer))
                {
                    updated++;
                }
                continue;
            }

            transaction = new Transaction
            {
                Id = Guid.CreateVersion7(),
                UserId = account.UserId,
                AccountId = account.Id,
                ExternalId = item.Id,
                Description = string.Empty,
            };
            Apply(transaction, item, categorizer);
            db.Transactions.Add(transaction);
            known[item.Id] = transaction;
            added++;
        }
        return new ImportResult(added, updated);
    }

    /// <summary>
    /// Call after the imported operations are saved. If the user changed the rules while they were
    /// being imported, the page that saved the rules categorized the operations it could see, but
    /// not these: categorize them now.
    /// </summary>
    public async Task RecheckRulesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var (userId, revision) in rulesRevisions)
        {
            if (await categorization.RulesRevisionAsync(userId, cancellationToken) != revision)
            {
                await categorization.RecategorizeAsync(userId, cancellationToken);
            }
        }
        rulesRevisions.Clear();
    }

    /// <returns>Whether anything changed.</returns>
    private static bool Apply(Transaction transaction, MonobankStatementItem item, Categorizer categorizer)
    {
        var before = Snapshot(transaction);

        transaction.Description = MonobankText.Clean(item.Description)?.Trim() ?? string.Empty;
        transaction.Amount = item.Amount / 100m;
        transaction.OperationAmount = item.OperationAmount / 100m;
        transaction.OperationCurrencyCode = item.CurrencyCode;
        transaction.CashbackAmount = item.CashbackAmount / 100m;
        transaction.Balance = item.Balance / 100m;
        transaction.Hold = item.Hold;
        transaction.Date = DateTimeOffset.FromUnixTimeSeconds(item.Time);
        transaction.MccCode = item.Mcc;
        transaction.Comment = Truncate(item.Comment, Transaction.CommentMaxLength);
        transaction.CounterName = Truncate(item.CounterName, Transaction.CounterNameMaxLength);
        transaction.CounterIban = MonobankText.Iban(item.CounterIban);
        transaction.MerchantKey = MerchantText.Normalize(transaction.Description);
        transaction.SearchText = MerchantText.SearchText(transaction.Description, transaction.CounterName);
        if (!transaction.IsManuallyCategorized)
        {
            var result = categorizer.Categorize(transaction.MerchantKey, transaction.SearchText, transaction.MccCode, transaction.Amount);
            transaction.CategoryId = result.CategoryId;
            transaction.CategoryRuleId = result.RuleId;
        }

        // The snapshots are boxed value tuples: Equals compares them field by field.
        return !before.Equals(Snapshot(transaction));
    }

    private static object Snapshot(Transaction t) => (
        t.Description, t.Amount, t.OperationAmount, t.OperationCurrencyCode, t.CashbackAmount, t.Balance,
        t.Hold, t.Date, t.MccCode, t.Comment, t.CounterName, t.CounterIban, t.CategoryId, t.CategoryRuleId);

    private static string? Truncate(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : MonobankText.Truncate(value, maxLength);
}
