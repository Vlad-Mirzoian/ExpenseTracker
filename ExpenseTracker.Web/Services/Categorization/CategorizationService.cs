using ExpenseTracker.Data;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Web.Services.Categorization;

/// <summary>
/// Loads a user's rules and categorizes saved operations again: after a change of the rules, and
/// for every user after a change of the categorization code (<see cref="Categorizer.Version"/>).
/// </summary>
public sealed class CategorizationService(AppDbContext db, ILogger<CategorizationService> logger)
{
    /// <summary>Operations read and written per database round trip.</summary>
    public const int BatchSize = 1000;

    /// <summary>Users categorized again per round of the background worker after a version change.</summary>
    public const int OutdatedUsersPerRound = 20;

    /// <summary>
    /// AppUser.CategorizedVersion of a user whose operations must be categorized again, e.g. because
    /// the rules changed: if the page that changed them cannot finish, the background worker does.
    /// </summary>
    public const int OutdatedVersion = 0;

    /// <summary>The user's rules and the revision they belong to (AppUser.RulesRevision).</summary>
    public async Task<(Categorizer Categorizer, int RulesRevision)> LoadAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        // The revision is read first: rules changed in between are newer than it, and the caller
        // that compares revisions afterwards categorizes once more instead of missing the change.
        var revision = await RulesRevisionAsync(userId, cancellationToken);
        var rules = await db.CategoryRules
            .AsNoTracking()
            .Where(r => r.UserId == userId)
            .Select(r => new RuleDefinition(r.Id, r.Match, r.Pattern, r.CategoryId, r.CreatedAt))
            .ToListAsync(cancellationToken);
        return (new Categorizer(rules), revision);
    }

    public Task<int> RulesRevisionAsync(Guid userId, CancellationToken cancellationToken = default) =>
        db.Users.Where(u => u.Id == userId).Select(u => u.RulesRevision).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// For code that categorized operations with rules of <paramref name="revision"/> and saved them:
    /// if the rules changed meanwhile, whoever changed them could not see these operations, so they
    /// are categorized again now (or, if that fails, by the background worker).
    /// </summary>
    public async Task RecategorizeIfRulesChangedAsync(Guid userId, int revision, CancellationToken cancellationToken = default)
    {
        if (await RulesRevisionAsync(userId, cancellationToken) == revision)
        {
            return;
        }
        await db.Users
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.CategorizedVersion, OutdatedVersion), cancellationToken);
        await RecategorizeAsync(userId, cancellationToken);
    }

    /// <summary>
    /// Categorizes all operations of the user again with the current rules and code; categories
    /// chosen by hand stay. Repeats if the rules change meanwhile.
    /// </summary>
    /// <returns>The number of operations whose category, rule or normalized text changed.</returns>
    public async Task<int> RecategorizeAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var changed = 0;
        for (var attempt = 1; ; attempt++)
        {
            var (categorizer, revision) = await LoadAsync(userId, cancellationToken);
            changed += await ApplyAsync(userId, categorizer, cancellationToken);

            var done = await db.Users
                .Where(u => u.Id == userId && u.RulesRevision == revision)
                .ExecuteUpdateAsync(setters => setters.SetProperty(u => u.CategorizedVersion, Categorizer.Version), cancellationToken);
            // Not done: the rules changed meanwhile (or the user is gone). Whoever changed them
            // categorizes too, so a few attempts are enough.
            if (done > 0 || attempt == 3)
            {
                return changed;
            }
        }
    }

    /// <summary>
    /// For the background worker: categorizes again the operations of users last categorized by
    /// an older version of the code, or whose rules changed without the operations following.
    /// A user that fails is logged and does not hold up the others.
    /// </summary>
    /// <returns>The number of users categorized.</returns>
    public async Task<int> RecategorizeOutdatedAsync(CancellationToken cancellationToken = default)
    {
        var userIds = await db.Users
            .Where(u => u.CategorizedVersion != Categorizer.Version)
            .OrderBy(u => u.Id)
            .Select(u => u.Id)
            .Take(OutdatedUsersPerRound)
            .ToListAsync(cancellationToken);
        var done = 0;
        foreach (var userId in userIds)
        {
            try
            {
                var changed = await RecategorizeAsync(userId, cancellationToken);
                logger.LogInformation("Categorized the operations of user {UserId} again: {Changed} changed", userId, changed);
                done++;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Categorizing the operations of user {UserId} again failed", userId);
                db.ChangeTracker.Clear();
            }
        }
        return done;
    }

    /// <summary>
    /// Reads the operations in batches and writes back the ones whose result differs. A row is
    /// written only if nobody changed it since it was read (xmin, the row version of PostgreSQL):
    /// a category chosen by hand or an import that categorized the row itself must not be undone.
    /// </summary>
    private async Task<int> ApplyAsync(Guid userId, Categorizer categorizer, CancellationToken cancellationToken)
    {
        var changed = 0;
        var after = Guid.Empty;
        while (true)
        {
            var rows = await db.Database
                .SqlQuery<StoredRow>($"""
                    SELECT "Id", "Description", "CounterName", "Amount", "MccCode", "IsManuallyCategorized",
                           "CategoryId", "CategoryRuleId", "MerchantKey", "SearchText", xmin::text::bigint AS "RowVersion"
                    FROM "Transactions"
                    WHERE "UserId" = {userId} AND "Id" > {after}
                    ORDER BY "Id"
                    LIMIT {BatchSize}
                    """)
                .ToListAsync(cancellationToken);
            if (rows.Count == 0)
            {
                return changed;
            }
            after = rows[^1].Id;

            var updates = new List<(StoredRow Row, string MerchantKey, string SearchText, Categorization Result)>();
            foreach (var row in rows)
            {
                var merchantKey = MerchantText.Normalize(row.Description);
                var searchText = MerchantText.SearchText(row.Description, row.CounterName);
                var result = row.IsManuallyCategorized
                    ? new Categorization(row.CategoryId, null)
                    : categorizer.Categorize(merchantKey, searchText, row.MccCode, row.Amount);
                if (merchantKey != row.MerchantKey || searchText != row.SearchText
                    || result.CategoryId != row.CategoryId || result.RuleId != row.CategoryRuleId)
                {
                    updates.Add((row, merchantKey, searchText, result));
                }
            }
            if (updates.Count == 0)
            {
                continue;
            }

            var ids = updates.Select(u => u.Row.Id).ToArray();
            var versions = updates.Select(u => u.Row.RowVersion).ToArray();
            var merchantKeys = updates.Select(u => u.MerchantKey).ToArray();
            var searchTexts = updates.Select(u => u.SearchText).ToArray();
            var categoryIds = updates.Select(u => u.Result.CategoryId).ToArray();
            var ruleIds = updates.Select(u => u.Result.RuleId).ToArray();
            changed += await db.Database.ExecuteSqlAsync($"""
                UPDATE "Transactions" AS t
                SET "MerchantKey" = v.merchant_key,
                    "SearchText" = v.search_text,
                    "CategoryId" = v.category_id,
                    "CategoryRuleId" = v.rule_id
                FROM unnest({ids}, {versions}, {merchantKeys}, {searchTexts}, {categoryIds}, {ruleIds})
                    AS v(id, row_version, merchant_key, search_text, category_id, rule_id)
                WHERE t."Id" = v.id AND t."UserId" = {userId} AND t.xmin::text::bigint = v.row_version
                """, cancellationToken);
        }
    }

    private sealed class StoredRow
    {
        public Guid Id { get; init; }

        public string Description { get; init; } = string.Empty;

        public string? CounterName { get; init; }

        public decimal Amount { get; init; }

        public int? MccCode { get; init; }

        public bool IsManuallyCategorized { get; init; }

        public Guid CategoryId { get; init; }

        public Guid? CategoryRuleId { get; init; }

        public string MerchantKey { get; init; } = string.Empty;

        public string SearchText { get; init; } = string.Empty;

        public long RowVersion { get; init; }
    }
}
