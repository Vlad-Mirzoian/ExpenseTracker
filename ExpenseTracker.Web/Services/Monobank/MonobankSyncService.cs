using System.Security.Cryptography;
using System.Text.Json;
using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>What one sync turn of a connection did.</summary>
public enum SyncStep
{
    /// <summary>Nothing was due, or the connection cannot be used.</summary>
    None,

    /// <summary>Read the list of accounts and jars.</summary>
    ClientInfo,

    /// <summary>Registered the webhook.</summary>
    Webhook,

    /// <summary>Requested again a window that came back cut short.</summary>
    Gap,

    /// <summary>Fetched new operations.</summary>
    Forward,

    /// <summary>Read again the operations since the oldest unsettled one (hold).</summary>
    Holds,

    /// <summary>Loaded older history.</summary>
    Backfill,
}

/// <summary>
/// The background sync with Monobank. Each turn of a connection makes at most one request, then
/// waits <see cref="MonobankSchedule.RequestInterval"/>, so Monobank's limit of one request per
/// minute per token is never exceeded. In order of priority a turn:
/// <list type="number">
/// <item>reads the accounts (client-info) once a day;</item>
/// <item>registers the webhook if <see cref="MonobankOptions.PublicBaseUrl"/> is set and it is not registered;</item>
/// <item>fetches new operations of an account that is behind;</item>
/// <item>every few hours reads again the operations since the oldest unsettled one, which the bank may have settled or cancelled;</item>
/// <item>loads older history in windows of up to 31 days, back <see cref="MonobankOptions.HistoryMonths"/> months.</item>
/// </list>
/// Only accounts counted in the statistics are synced. Designed for a single app instance.
/// </summary>
public sealed class MonobankSyncService(
    AppDbContext db,
    MonobankClient client,
    MonobankTokenProtector protector,
    TransactionImporter importer,
    TimeProvider time,
    IOptions<MonobankOptions> options,
    ILogger<MonobankSyncService> logger)
{
    /// <summary>Connections and webhook events handled per round; the rest wait for the next one.</summary>
    public const int BatchSize = 100;

    /// <summary>Processed webhook events are kept this long for troubleshooting.</summary>
    public static readonly TimeSpan WebhookEventRetention = TimeSpan.FromDays(7);

    private const string WebhookEventFailed = "Не вдалося імпортувати подію.";

    private MonobankOptions Options => options.Value;

    /// <summary>One round of the worker: webhook events, then every connection whose next request is due.</summary>
    public async Task RunDueAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await ProcessWebhookEventsAsync(cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Processing Monobank webhook events failed");
            db.ChangeTracker.Clear();
        }

        var now = time.GetUtcNow();
        var due = await db.MonobankConnections
            .Where(c => c.Status == MonobankConnectionStatus.Active
                        && c.NextRequestAt <= now
                        && (c.IdleUntil == null || c.IdleUntil <= now))
            .OrderBy(c => c.NextRequestAt)
            .Select(c => c.UserId)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        foreach (var userId in due)
        {
            await SyncNextAsync(userId, cancellationToken);
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Makes the most important request that is due for this user, if any.</summary>
    public async Task<SyncStep> SyncNextAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var connection = await db.MonobankConnections
            .Include(c => c.Accounts)
            .SingleOrDefaultAsync(c => c.UserId == userId, cancellationToken);
        if (connection is null
            || connection.Status != MonobankConnectionStatus.Active
            || connection.NextRequestAt > now
            || connection.IdleUntil > now)
        {
            return SyncStep.None;
        }

        var oldestHolds = await OldestHoldsAsync(userId, now, cancellationToken);
        var (step, account) = Plan(connection, now, oldestHolds);
        if (step == SyncStep.None)
        {
            await db.SaveChangesAsync(cancellationToken);
            // Leave the connection alone until something is due, so idle connections do not fill
            // every round. Not if the user asked for an update meanwhile: that must not wait.
            var idleUntil = NextDueAt(connection, now, oldestHolds);
            var refreshSeen = connection.RefreshRequestedAt;
            var tokenSeen = connection.ProtectedToken;
            await db.MonobankConnections
                .Where(c => c.UserId == userId && c.RefreshRequestedAt == refreshSeen && c.ProtectedToken == tokenSeen)
                .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.IdleUntil, idleUntil), cancellationToken);
            return step;
        }

        string token;
        try
        {
            token = protector.Unprotect(connection.ProtectedToken);
        }
        catch (CryptographicException ex)
        {
            logger.LogWarning(ex, "The Monobank token of user {UserId} cannot be decrypted", userId);
            connection.Status = MonobankConnectionStatus.InvalidToken;
            connection.LastError = MonobankMessages.TokenUnreadable;
            await db.SaveChangesAsync(cancellationToken);
            return SyncStep.None;
        }

        // Monobank counts failed requests too: the slot is taken and saved before the request,
        // so it holds whatever happens next.
        connection.NextRequestAt = now + MonobankSchedule.RequestInterval;
        connection.IdleUntil = null;
        var protectedToken = connection.ProtectedToken;
        // As stored: a step that got its answer clears the count in memory before saving it.
        var failedBefore = account?.FailedAttempts ?? 0;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await RunStepAsync(connection, step, account, token, now, cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The user saved a new token meanwhile: what this turn did with the old one is dropped.
            logger.LogInformation("The Monobank token of user {UserId} was replaced during a sync turn", userId);
            db.ChangeTracker.Clear();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // E.g. the import could not be saved. The other connections go on; this one waits.
            logger.LogError(ex, "Monobank sync step {Step} of user {UserId} failed", step, userId);
            db.ChangeTracker.Clear();
            if (account is not null)
            {
                // Probably something in this account's statement: the other accounts go on.
                var attempts = failedBefore + 1;
                await db.BankAccounts
                    .Where(a => a.Id == account.Id && a.Connection.ProtectedToken == protectedToken)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(a => a.FailedAttempts, attempts)
                        .SetProperty(a => a.RetryAt, now + MonobankSchedule.AccountRetryDelay(attempts))
                        .SetProperty(a => a.LastError, MonobankMessages.SyncFailed), cancellationToken);
            }
            else
            {
                await db.MonobankConnections
                    .Where(c => c.UserId == userId && c.ProtectedToken == protectedToken)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.NextRequestAt, now + MonobankSchedule.ErrorDelay)
                        .SetProperty(c => c.LastError, MonobankMessages.SyncFailed), cancellationToken);
            }
        }
        return step;
    }

    /// <summary>
    /// Makes the request of <paramref name="step"/> and saves its result. Answers of Monobank
    /// and network errors are recorded on the connection; anything else is thrown.
    /// </summary>
    private async Task RunStepAsync(
        MonobankConnection connection, SyncStep step, BankAccount? account, string token, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var userId = connection.UserId;
        try
        {
            switch (step)
            {
                case SyncStep.ClientInfo:
                    await ReadClientInfoAsync(connection, token, now, cancellationToken);
                    break;
                case SyncStep.Webhook:
                    await RegisterWebhookAsync(connection, token, now, cancellationToken);
                    break;
                case SyncStep.Gap:
                    await FetchGapAsync(account!, token, cancellationToken);
                    break;
                case SyncStep.Forward:
                    await FetchForwardAsync(account!, token, now, cancellationToken);
                    break;
                case SyncStep.Holds:
                    await RecheckHoldsAsync(account!, token, now, cancellationToken);
                    break;
                case SyncStep.Backfill:
                    await FetchBackfillAsync(account!, token, now, cancellationToken);
                    break;
            }
            if (connection.Status == MonobankConnectionStatus.Active)
            {
                connection.LastError = null;
            }
            if (account is not null)
            {
                account.FailedAttempts = 0;
                account.RetryAt = null;
                account.LastError = null;
            }
        }
        catch (MonobankApiException ex) when (ex.IsInvalidToken)
        {
            logger.LogWarning("Monobank rejected the token of user {UserId}: {Error}", userId, ex.Message);
            connection.Status = MonobankConnectionStatus.InvalidToken;
            connection.LastError = MonobankMessages.TokenRejected;
        }
        catch (MonobankApiException ex) when (ex.IsRateLimited)
        {
            logger.LogWarning("Monobank rate-limited user {UserId}", userId);
            connection.NextRequestAt = now + MonobankSchedule.RateLimitedDelay;
        }
        catch (MonobankApiException ex) when (step == SyncStep.Webhook)
        {
            // The address is the administrator's setting, not something the user can fix.
            logger.LogWarning("Monobank did not accept the webhook of user {UserId}: {Error}", userId, ex.Message);
        }
        catch (MonobankApiException ex) when (account is not null)
        {
            // Monobank answered, so the connection works; the request for this account did not.
            // The account waits longer after each failure, and the other accounts go on.
            logger.LogWarning("Monobank statement {Step} of account {AccountId} failed: {Error}", step, account.Id, ex.Message);
            connection.LastError = null;
            account.FailedAttempts++;
            account.RetryAt = now + MonobankSchedule.AccountRetryDelay(account.FailedAttempts);
            account.LastError = MonobankMessages.ApiError((int)ex.StatusCode);
            if (account.FailedAttempts == 1)
            {
                // E.g. the card was closed: read the list of accounts again, which marks it inactive.
                connection.LastClientInfoAt = null;
            }
        }
        catch (MonobankApiException ex)
        {
            logger.LogWarning("Monobank request {Step} of user {UserId} failed: {Error}", step, userId, ex.Message);
            connection.NextRequestAt = now + MonobankSchedule.ErrorDelay;
            connection.LastError = MonobankMessages.ApiError((int)ex.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
                                   || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Monobank request {Step} of user {UserId} failed", step, userId);
            connection.NextRequestAt = now + MonobankSchedule.ErrorDelay;
            connection.LastError = MonobankMessages.Unavailable;
        }

        await db.SaveChangesAsync(cancellationToken);
        await importer.RecheckRulesAsync(cancellationToken);
    }

    /// <summary>
    /// Imports operations that arrived by webhook. Events for accounts that are not synced are skipped.
    /// </summary>
    public async Task<int> ProcessWebhookEventsAsync(CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var events = await db.MonobankWebhookEvents
            .AsNoTracking()
            .Where(e => e.ProcessedAt == null)
            .OrderBy(e => e.ReceivedAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        // Each event is saved on its own: one that cannot be imported must not hold up the rest.
        foreach (var webhookEvent in events)
        {
            db.ChangeTracker.Clear();
            db.MonobankWebhookEvents.Attach(webhookEvent);
            try
            {
                webhookEvent.Error = await ImportWebhookEventAsync(webhookEvent, cancellationToken);
                webhookEvent.ProcessedAt = now;
                await db.SaveChangesAsync(cancellationToken);
                await importer.RecheckRulesAsync(cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(ex, "Monobank webhook event {EventId} of user {UserId} could not be imported", webhookEvent.Id, webhookEvent.UserId);
                db.ChangeTracker.Clear();
                await db.MonobankWebhookEvents
                    .Where(e => e.Id == webhookEvent.Id)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(e => e.ProcessedAt, now)
                        .SetProperty(e => e.Error, WebhookEventFailed), cancellationToken);
            }
        }
        db.ChangeTracker.Clear();

        var keepAfter = now - WebhookEventRetention;
        await db.MonobankWebhookEvents
            .Where(e => e.ProcessedAt != null && e.ProcessedAt < keepAfter)
            .ExecuteDeleteAsync(cancellationToken);
        return events.Count;
    }

    private (SyncStep Step, BankAccount? Account) Plan(
        MonobankConnection connection, DateTimeOffset now, IReadOnlyDictionary<Guid, DateTimeOffset> oldestHolds)
    {
        if (connection.LastClientInfoAt is not { } clientInfoAt || now - clientInfoAt >= MonobankSchedule.ClientInfoInterval)
        {
            return (SyncStep.ClientInfo, null);
        }
        // A failing registration (e.g. a wrong PublicBaseUrl) must not hold up the statements.
        if (Options.WebhooksEnabled
            && connection.WebhookBaseUrl != Options.PublicBaseUrl!.AbsoluteUri
            && (connection.WebhookAttemptAt is not { } attemptAt || now - attemptAt >= MonobankSchedule.WebhookRetryInterval))
        {
            return (SyncStep.Webhook, null);
        }

        var historyStart = HistoryStart(now);
        // An account waiting after failed requests does not take the turns of the others.
        var accounts = connection.Accounts
            .Where(a => a.IsActive && a.IncludeInStats && (a.RetryAt is null || a.RetryAt <= now))
            .ToList();
        foreach (var account in accounts.Where(a => !a.BackfillDone && a.BackfilledFrom <= historyStart))
        {
            account.BackfillDone = true;
        }

        if (accounts.FirstOrDefault(a => a.GapFrom is not null && a.GapTo is not null) is { } withGap)
        {
            return (SyncStep.Gap, withGap);
        }
        if (accounts.FirstOrDefault(a => a.SyncedUntil is null) is { } neverSynced)
        {
            return (SyncStep.Forward, neverSynced);
        }

        var pollInterval = IsWebhookActive(connection) ? MonobankSchedule.WebhookPollInterval : Options.PollInterval;
        var behind = accounts
            .Where(a => a.SyncedUntil <= now - pollInterval
                        || (connection.RefreshRequestedAt is { } refresh && a.SyncedUntil < refresh))
            .OrderBy(a => a.SyncedUntil)
            .FirstOrDefault();
        if (behind is not null)
        {
            return (SyncStep.Forward, behind);
        }

        var withHolds = accounts
            .Where(a => oldestHolds.TryGetValue(a.Id, out var oldest) && HoldsDueAt(a, oldest) <= now)
            .OrderBy(a => oldestHolds[a.Id])
            .FirstOrDefault();
        if (withHolds is not null)
        {
            return (SyncStep.Holds, withHolds);
        }

        var backfill = accounts
            .Where(a => !a.BackfillDone && a.BackfilledFrom is not null)
            .OrderByDescending(a => a.BackfilledFrom)
            .FirstOrDefault();
        return backfill is null ? (SyncStep.None, null) : (SyncStep.Backfill, backfill);
    }

    /// <summary>
    /// When <see cref="Plan"/> will next find something to do, if nothing changes meanwhile; at
    /// most <see cref="MonobankSchedule.MaxIdle"/> ahead.
    /// </summary>
    private DateTimeOffset NextDueAt(
        MonobankConnection connection, DateTimeOffset now, IReadOnlyDictionary<Guid, DateTimeOffset> oldestHolds)
    {
        var next = now + MonobankSchedule.MaxIdle;
        if (connection.LastClientInfoAt is { } clientInfoAt)
        {
            next = Min(next, clientInfoAt + MonobankSchedule.ClientInfoInterval);
        }
        if (Options.WebhooksEnabled && !IsWebhookActive(connection) && connection.WebhookAttemptAt is { } attemptAt)
        {
            next = Min(next, attemptAt + MonobankSchedule.WebhookRetryInterval);
        }

        var pollInterval = IsWebhookActive(connection) ? MonobankSchedule.WebhookPollInterval : Options.PollInterval;
        foreach (var account in connection.Accounts.Where(a => a.IsActive && a.IncludeInStats))
        {
            if (account.RetryAt is { } retryAt && retryAt > now)
            {
                next = Min(next, retryAt);
            }
            else
            {
                if (account.SyncedUntil is { } syncedUntil)
                {
                    next = Min(next, syncedUntil + pollInterval);
                }
                if (oldestHolds.TryGetValue(account.Id, out var oldestHold))
                {
                    next = Min(next, HoldsDueAt(account, oldestHold));
                }
            }
        }
        // Never «due now»: the plan has just found nothing to do.
        return Max(next, now + MonobankSchedule.TickInterval);
    }

    private async Task ReadClientInfoAsync(MonobankConnection connection, string token, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var info = await client.GetClientInfoAsync(token, cancellationToken);
        if (info.ClientId is { Length: > 0 } clientId
            && connection.ClientId != clientId
            && await db.MonobankConnections.AnyAsync(c => c.ClientId == clientId && c.UserId != connection.UserId, cancellationToken))
        {
            // Connected before each Monobank account could have only one user (or the token was
            // replaced by one of someone else's account): the other user keeps it.
            logger.LogWarning("The Monobank account of user {UserId} is connected to another user", connection.UserId);
            connection.Status = MonobankConnectionStatus.InvalidToken;
            connection.LastError = MonobankMessages.AlreadyConnectedElsewhere;
            return;
        }
        MonobankAccountMapper.Apply(connection, info, now);

        // Monobank turns the webhook off after failed deliveries; then it has to be set again.
        if (Options.WebhooksEnabled
            && !MonobankWebhooks.IsConnectionUrl(Options.PublicBaseUrl!, connection.WebhookSecretHash, info.WebHookUrl))
        {
            connection.WebhookBaseUrl = null;
        }
    }

    private async Task RegisterWebhookAsync(MonobankConnection connection, string token, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var baseUrl = Options.PublicBaseUrl!;
        var secret = MonobankWebhooks.NewSecret();
        connection.WebhookSecretHash = MonobankWebhooks.HashSecret(secret);
        connection.WebhookBaseUrl = null;
        connection.WebhookAttemptAt = now;
        // Monobank checks the URL with a GET request before it answers, so the secret must be saved first.
        await db.SaveChangesAsync(cancellationToken);

        await client.SetWebhookAsync(token, MonobankWebhooks.Url(baseUrl, secret), cancellationToken);
        connection.WebhookBaseUrl = baseUrl.AbsoluteUri;
    }

    private async Task FetchForwardAsync(BankAccount account, string token, DateTimeOffset now, CancellationToken cancellationToken)
    {
        DateTimeOffset from, to;
        if (account.SyncedUntil is { } syncedUntil)
        {
            from = syncedUntil - MonobankSchedule.ForwardOverlap;
            // After a long pause, catch up one window at a time.
            to = Min(now, from + MonobankClient.MaxStatementWindow);
        }
        else
        {
            from = now - MonobankClient.MaxStatementWindow;
            to = now;
        }

        var items = await client.GetStatementAsync(token, account.ExternalId, from, to, cancellationToken);
        await importer.ImportAsync(account, items, cancellationToken);

        var cutAt = CutShortAt(items, to);
        if (account.SyncedUntil is null)
        {
            // The first window: what it missed is older history, which the backfill loads anyway.
            account.BackfilledFrom = cutAt ?? from;
            account.BackfillDone = account.BackfilledFrom <= HistoryStart(now);
        }
        else if (cutAt is { } gapTo)
        {
            account.GapFrom = from;
            account.GapTo = gapTo;
        }
        account.SyncedUntil = to;
    }

    /// <summary>
    /// Reads the statement again from the oldest unsettled operation: settled ones are updated
    /// (amount, description, hold), and holds Monobank no longer lists, e.g. a released deposit,
    /// are removed.
    /// </summary>
    private async Task RecheckHoldsAsync(BankAccount account, string token, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var windowStart = now - MonobankClient.MaxStatementWindow;
        var from = await db.Transactions
            .Where(t => t.AccountId == account.Id && t.Hold && t.Date >= windowStart)
            .MinAsync(t => (DateTimeOffset?)t.Date, cancellationToken) ?? now;

        var items = await client.GetStatementAsync(token, account.ExternalId, from, now, cancellationToken);
        await importer.ImportAsync(account, items, cancellationToken);

        if (CutShortAt(items, now) is null)
        {
            // Only holds older than the forward overlap: a new operation may not be listed yet.
            var listed = items.Select(i => i.Id).ToList();
            var listedBy = now - MonobankSchedule.ForwardOverlap;
            var gone = await db.Transactions
                .Where(t => t.AccountId == account.Id && t.Hold && t.Date >= from && t.Date <= listedBy && !listed.Contains(t.ExternalId))
                .ToListAsync(cancellationToken);
            db.Transactions.RemoveRange(gone);
        }
        account.HoldsCheckedAt = now;
    }

    /// <summary>The oldest unsettled operation of each account, within the last statement window.</summary>
    private Task<Dictionary<Guid, DateTimeOffset>> OldestHoldsAsync(Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var windowStart = now - MonobankClient.MaxStatementWindow;
        return db.Transactions
            .Where(t => t.UserId == userId && t.Hold && t.Date >= windowStart)
            .GroupBy(t => t.AccountId)
            .Select(g => new { AccountId = g.Key, Oldest = g.Min(t => t.Date) })
            .ToDictionaryAsync(x => x.AccountId, x => x.Oldest, cancellationToken);
    }

    /// <summary>
    /// Holds are read again <see cref="MonobankSchedule.HoldRecheckInterval"/> after the last check,
    /// and not before the oldest of them is that old.
    /// </summary>
    private static DateTimeOffset HoldsDueAt(BankAccount account, DateTimeOffset oldestHold) =>
        Max(account.HoldsCheckedAt ?? oldestHold, oldestHold) + MonobankSchedule.HoldRecheckInterval;

    private async Task FetchGapAsync(BankAccount account, string token, CancellationToken cancellationToken)
    {
        var from = account.GapFrom!.Value;
        var to = account.GapTo!.Value;
        var items = await client.GetStatementAsync(token, account.ExternalId, from, to, cancellationToken);
        await importer.ImportAsync(account, items, cancellationToken);

        if (CutShortAt(items, to) is { } gapTo && gapTo > from)
        {
            account.GapTo = gapTo;
        }
        else
        {
            account.GapFrom = null;
            account.GapTo = null;
        }
    }

    private async Task FetchBackfillAsync(BankAccount account, string token, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var historyStart = HistoryStart(now);
        var to = account.BackfilledFrom!.Value;
        var from = Max(historyStart, to - MonobankClient.MaxStatementWindow);

        var items = await client.GetStatementAsync(token, account.ExternalId, from, to, cancellationToken);
        await importer.ImportAsync(account, items, cancellationToken);

        if (CutShortAt(items, to) is { } cutAt)
        {
            account.BackfilledFrom = cutAt;
        }
        else
        {
            account.BackfilledFrom = from;
            account.BackfillDone = from <= historyStart;
        }
    }

    private async Task<string?> ImportWebhookEventAsync(MonobankWebhookEvent webhookEvent, CancellationToken cancellationToken)
    {
        MonobankWebhookPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<MonobankWebhookPayload>(webhookEvent.Payload, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return "Не вдалося розібрати подію.";
        }
        if (payload is not { Type: MonobankWebhookPayload.StatementItemType, Data: { Account: { } accountId, StatementItem: { } item } })
        {
            return "Подія не містить операції.";
        }

        var account = await db.BankAccounts
            .SingleOrDefaultAsync(a => a.UserId == webhookEvent.UserId && a.ExternalId == accountId, cancellationToken);
        if (account is not { IsActive: true, IncludeInStats: true })
        {
            return "Рахунок не синхронізується.";
        }

        await importer.ImportAsync(account, [item], cancellationToken);
        return null;
    }

    private bool IsWebhookActive(MonobankConnection connection) =>
        Options.WebhooksEnabled && connection.WebhookBaseUrl == Options.PublicBaseUrl!.AbsoluteUri;

    private DateTimeOffset HistoryStart(DateTimeOffset now) => now.AddMonths(-Options.HistoryMonths);

    /// <summary>
    /// When a window came back full, the time up to which it still has to be requested again
    /// (its oldest operation); <c>null</c> when the window is complete.
    /// </summary>
    private static DateTimeOffset? CutShortAt(IReadOnlyList<MonobankStatementItem> items, DateTimeOffset to)
    {
        if (items.Count < MonobankClient.MaxStatementItems)
        {
            return null;
        }
        var oldest = DateTimeOffset.FromUnixTimeSeconds(items.Min(i => i.Time));
        // Always move on, even if a whole window of operations shares one second.
        return oldest < to ? oldest : to - TimeSpan.FromSeconds(1);
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
