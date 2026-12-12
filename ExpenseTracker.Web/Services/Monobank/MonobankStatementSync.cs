using System.Security.Cryptography;
using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Web.Services.Monobank;

public enum SyncStatus
{
    NotConnected,
    NotDue,
    Synced,
    Failed,
}

public sealed record SyncOutcome(SyncStatus Status, int Imported = 0);

/// <summary>
/// Imports the last 30 days of the default card statement when a page is opened, at most once per
/// 60 seconds per user. This is a stopgap: a background worker replaces it.
/// </summary>
public sealed class MonobankStatementSync(
    AppDbContext db,
    MonobankClient client,
    MonobankTokenProtector protector,
    TimeProvider time,
    ILogger<MonobankStatementSync> logger)
{
    public static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan Window = TimeSpan.FromDays(30);

    public async Task<SyncOutcome> SyncIfDueAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var dueBefore = now - MinInterval;

        // Claim the attempt in one statement, so parallel requests of the same user cannot both
        // call Monobank. The attempt is recorded even if the call fails: Monobank counts it too.
        var claimed = await db.MonobankConnections
            .Where(c => c.UserId == userId && (c.LastSyncAttemptAt == null || c.LastSyncAttemptAt <= dueBefore))
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.LastSyncAttemptAt, now), cancellationToken);
        if (claimed == 0)
        {
            var connected = await db.MonobankConnections.AnyAsync(c => c.UserId == userId, cancellationToken);
            return new SyncOutcome(connected ? SyncStatus.NotDue : SyncStatus.NotConnected);
        }

        var protectedToken = await db.MonobankConnections
            .Where(c => c.UserId == userId)
            .Select(c => c.ProtectedToken)
            .SingleAsync(cancellationToken);

        IReadOnlyList<MonobankStatementItem> items;
        try
        {
            var token = protector.Unprotect(protectedToken);
            items = await client.GetStatementAsync(token, MonobankClient.DefaultAccount, now - Window, now, cancellationToken);
        }
        catch (Exception ex) when (ex is MonobankApiException or HttpRequestException or CryptographicException
                                   || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Monobank statement request failed for user {UserId}", userId);
            return new SyncOutcome(SyncStatus.Failed);
        }

        var imported = await ImportAsync(userId, items, cancellationToken);
        logger.LogInformation("Imported {Count} new transactions for user {UserId}", imported, userId);
        return new SyncOutcome(SyncStatus.Synced, imported);
    }

    private async Task<int> ImportAsync(Guid userId, IReadOnlyList<MonobankStatementItem> items, CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return 0;
        }

        var externalIds = items.Select(i => i.Id).ToList();
        var known = await db.Transactions
            .Where(t => t.UserId == userId && externalIds.Contains(t.ExternalId))
            .Select(t => t.ExternalId)
            .ToListAsync(cancellationToken);
        var knownIds = known.ToHashSet();
        var categoryByMcc = await LoadCategoryByMccAsync(cancellationToken);

        var added = 0;
        foreach (var item in items.DistinctBy(i => i.Id).Where(i => !knownIds.Contains(i.Id)))
        {
            db.Transactions.Add(new Transaction
            {
                Id = Guid.CreateVersion7(),
                UserId = userId,
                ExternalId = item.Id,
                Description = item.Description ?? string.Empty,
                Amount = item.Amount / 100m,
                Date = DateTimeOffset.FromUnixTimeSeconds(item.Time),
                MccCode = item.Mcc,
                CategoryId = categoryByMcc.GetValueOrDefault(item.Mcc, BuiltInCategories.Other),
            });
            added++;
        }

        await db.SaveChangesAsync(cancellationToken);
        return added;
    }

    private async Task<Dictionary<int, Guid>> LoadCategoryByMccAsync(CancellationToken cancellationToken)
    {
        var categories = await db.Categories
            .AsNoTracking()
            .Where(c => c.IsBuiltIn)
            .Select(c => new { c.Id, c.MccCodes })
            .ToListAsync(cancellationToken);

        var map = new Dictionary<int, Guid>();
        foreach (var category in categories)
        {
            foreach (var mcc in category.MccCodes)
            {
                map.TryAdd(mcc, category.Id);
            }
        }
        return map;
    }
}
