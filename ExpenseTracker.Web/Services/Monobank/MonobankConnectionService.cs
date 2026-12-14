using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ExpenseTracker.Web.Services.Monobank;

/// <summary>The result of checking a token with client-info: the info or a message for the form.</summary>
public sealed record TokenCheck(MonobankClientInfo? ClientInfo, string? Error);

/// <summary>The sync state shown above the statistics.</summary>
/// <param name="UpdatedAt">All counted accounts are complete up to this time; <c>null</c> before the first fetch.</param>
/// <param name="HistoryMonthsLoaded">Months of history loaded for every counted account.</param>
/// <param name="RefreshExpectedAt">An «update now» request is pending and should be served about then.</param>
public sealed record MonobankStatus(
    bool TokenInvalid,
    string? LastError,
    bool HasAccountsInStats,
    DateTimeOffset? UpdatedAt,
    bool LoadingHistory,
    int HistoryMonthsLoaded,
    int HistoryMonths,
    DateTimeOffset? RefreshExpectedAt)
{
    /// <summary>Data is on its way: the first fetch, the history or a requested update.</summary>
    public bool InProgress => !TokenInvalid && HasAccountsInStats
                              && (UpdatedAt is null || LoadingHistory || RefreshExpectedAt is not null);
}

public sealed record AccountView(Guid Id, string Title, BankAccountKind Kind, bool IncludeInStats, bool CanCountInStats, bool IsActive);

public sealed record MonobankSettings(
    MonobankStatus Status,
    string? ClientName,
    IReadOnlyList<AccountView> Accounts,
    bool WebhooksEnabled,
    bool WebhookRegistered);

/// <summary>
/// The user's side of the Monobank connection: checking and replacing the token, choosing the
/// counted accounts, asking for an update and reading the sync state. Page loads never call Monobank.
/// </summary>
public sealed class MonobankConnectionService(
    AppDbContext db,
    MonobankClient client,
    MonobankTokenProtector protector,
    TimeProvider time,
    IOptions<MonobankOptions> options,
    ILogger<MonobankConnectionService> logger)
{
    private MonobankOptions Options => options.Value;

    /// <summary>
    /// Asks Monobank for client-info. Uses this token's one request per minute. A Monobank account
    /// already connected to another user is refused.
    /// </summary>
    /// <param name="userId">The user who replaces the token; <c>null</c> at sign-up.</param>
    public async Task<TokenCheck> CheckTokenAsync(string token, Guid? userId = null, CancellationToken cancellationToken = default)
    {
        try
        {
            var info = await client.GetClientInfoAsync(token, cancellationToken);
            if (await IsConnectedToAnotherUserAsync(info.ClientId, userId, cancellationToken))
            {
                return new TokenCheck(null, MonobankMessages.AlreadyConnected);
            }
            return new TokenCheck(info, null);
        }
        catch (MonobankApiException ex) when (ex.IsInvalidToken)
        {
            return new TokenCheck(null, MonobankMessages.TokenNotAccepted);
        }
        catch (MonobankApiException ex) when (ex.IsRateLimited)
        {
            return new TokenCheck(null, MonobankMessages.TooManyRequests);
        }
        catch (Exception ex) when (ex is MonobankApiException or HttpRequestException or System.Text.Json.JsonException
                                   || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Monobank token check failed");
            return new TokenCheck(null, MonobankMessages.CannotReach);
        }
    }

    /// <summary>Whether another user's connection has this Monobank client id.</summary>
    public Task<bool> IsConnectedToAnotherUserAsync(string? clientId, Guid? userId, CancellationToken cancellationToken = default) =>
        string.IsNullOrEmpty(clientId)
            ? Task.FromResult(false)
            : db.MonobankConnections.AnyAsync(c => c.ClientId == clientId && (userId == null || c.UserId != userId), cancellationToken);

    /// <summary>A new connection with the accounts from a successful <see cref="CheckTokenAsync"/>.</summary>
    public MonobankConnection CreateConnection(string token, MonobankClientInfo info)
    {
        var now = time.GetUtcNow();
        var connection = new MonobankConnection
        {
            ProtectedToken = protector.Protect(token),
            CreatedAt = now,
            Status = MonobankConnectionStatus.Active,
            // The check has just used this token's request.
            NextRequestAt = now + MonobankSchedule.RequestInterval,
        };
        MonobankAccountMapper.Apply(connection, info, now);
        return connection;
    }

    /// <summary>Connects Monobank for a user who has no connection: signed up without a token or disconnected.</summary>
    public async Task<OperationResult> ConnectAsync(Guid userId, string token, CancellationToken cancellationToken = default)
    {
        if (await db.MonobankConnections.AnyAsync(c => c.UserId == userId, cancellationToken))
        {
            return OperationResult.Invalid(MonobankMessages.AlreadyConnectedHere);
        }
        var check = await CheckTokenAsync(token, userId, cancellationToken);
        if (check.ClientInfo is not { } info)
        {
            return OperationResult.Invalid(check.Error!);
        }

        var connection = CreateConnection(token, info);
        connection.UserId = userId;
        db.MonobankConnections.Add(connection);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return OperationResult.Ok;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A parallel request connected this user, or the same Monobank account to another user.
            return OperationResult.Invalid(MonobankMessages.AlreadyConnected);
        }
    }

    /// <summary>
    /// Removes the connection with its accounts and their operations (the database cascades the
    /// delete); groups and rules stay. A sync turn running meanwhile fails to save and is dropped.
    /// A webhook registered at Monobank stays there, and its events are ignored.
    /// </summary>
    public async Task<OperationResult> DisconnectAsync(Guid userId, CancellationToken cancellationToken = default) =>
        await db.MonobankConnections.Where(c => c.UserId == userId).ExecuteDeleteAsync(cancellationToken) == 0
            ? OperationResult.NotFound("Підключення до Monobank не знайдено.")
            : OperationResult.Ok;

    public async Task<OperationResult> ReplaceTokenAsync(Guid userId, string token, CancellationToken cancellationToken = default)
    {
        var connection = await db.MonobankConnections
            .Include(c => c.Accounts)
            .SingleOrDefaultAsync(c => c.UserId == userId, cancellationToken);
        if (connection is null)
        {
            return OperationResult.NotFound("Підключення до Monobank не знайдено.");
        }

        var check = await CheckTokenAsync(token, userId, cancellationToken);
        if (check.ClientInfo is not { } info)
        {
            return OperationResult.Invalid(check.Error!);
        }

        var now = time.GetUtcNow();
        connection.ProtectedToken = protector.Protect(token);
        connection.Status = MonobankConnectionStatus.Active;
        connection.LastError = null;
        connection.NextRequestAt = now + MonobankSchedule.RequestInterval;
        connection.IdleUntil = null;
        // The webhook belongs to the old token.
        connection.WebhookBaseUrl = null;
        connection.WebhookAttemptAt = null;
        foreach (var account in connection.Accounts)
        {
            // The new token may well fix them.
            account.FailedAttempts = 0;
            account.RetryAt = null;
            account.LastError = null;
        }
        MonobankAccountMapper.Apply(connection, info, now);
        await db.SaveChangesAsync(cancellationToken);
        return OperationResult.Ok;
    }

    /// <summary>
    /// Counts exactly the given accounts in the statistics. Accounts in other currencies cannot be counted.
    /// </summary>
    public async Task<OperationResult> SetAccountsInStatsAsync(
        Guid userId, IReadOnlyCollection<Guid> accountIds, CancellationToken cancellationToken = default)
    {
        var accounts = await db.BankAccounts.Where(a => a.UserId == userId).ToListAsync(cancellationToken);
        if (accounts.Count == 0)
        {
            return OperationResult.NotFound("Рахунків не знайдено.");
        }
        foreach (var account in accounts)
        {
            account.IncludeInStats = account.CanCountInStats && accountIds.Contains(account.Id);
        }
        await db.SaveChangesAsync(cancellationToken);
        // A newly counted account is synced at the next turn.
        await db.MonobankConnections
            .Where(c => c.UserId == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.IdleUntil, (DateTimeOffset?)null), cancellationToken);
        return OperationResult.Ok;
    }

    /// <summary>
    /// Asks the background sync to fetch new operations of every counted account at its next turn.
    /// </summary>
    /// <returns>About when that turn comes, or <c>null</c> when the connection cannot sync.</returns>
    public async Task<DateTimeOffset?> RequestRefreshAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var updated = await db.MonobankConnections
            .Where(c => c.UserId == userId && c.Status == MonobankConnectionStatus.Active)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(c => c.RefreshRequestedAt, now)
                .SetProperty(c => c.IdleUntil, (DateTimeOffset?)null), cancellationToken);
        if (updated == 0)
        {
            return null;
        }
        var nextRequestAt = await db.MonobankConnections
            .Where(c => c.UserId == userId)
            .Select(c => c.NextRequestAt)
            .SingleAsync(cancellationToken);
        return nextRequestAt > now ? nextRequestAt : now;
    }

    public async Task<MonobankStatus?> GetStatusAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var connection = await LoadAsync(userId, cancellationToken);
        return connection is null ? null : StatusOf(connection);
    }

    public async Task<MonobankSettings?> GetSettingsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var connection = await LoadAsync(userId, cancellationToken);
        if (connection is null)
        {
            return null;
        }

        var accounts = connection.Accounts
            .OrderByDescending(a => a.IsActive)
            .ThenBy(a => a.Kind)
            .ThenByDescending(a => a.CanCountInStats)
            .ThenBy(a => a.Title, StringComparer.CurrentCulture)
            .Select(a => new AccountView(a.Id, a.Title, a.Kind, a.IncludeInStats, a.CanCountInStats, a.IsActive))
            .ToList();
        return new MonobankSettings(
            StatusOf(connection),
            connection.ClientName,
            accounts,
            Options.WebhooksEnabled,
            Options.WebhooksEnabled && connection.WebhookBaseUrl == Options.PublicBaseUrl!.AbsoluteUri);
    }

    private Task<MonobankConnection?> LoadAsync(Guid userId, CancellationToken cancellationToken) =>
        db.MonobankConnections
            .AsNoTracking()
            .Include(c => c.Accounts)
            .SingleOrDefaultAsync(c => c.UserId == userId, cancellationToken);

    private MonobankStatus StatusOf(MonobankConnection connection)
    {
        var now = time.GetUtcNow();
        var counted = connection.Accounts.Where(a => a.IsActive && a.IncludeInStats).ToList();
        var historyMonths = Options.HistoryMonths;

        DateTimeOffset? updatedAt = counted.Count > 0 && counted.All(a => a.SyncedUntil is not null)
            ? counted.Min(a => a.SyncedUntil)
            : null;
        var monthsLoaded = counted.Count == 0 ? 0 : counted.Min(a => MonthsLoaded(a, now, historyMonths));
        // An account that waits after failures is not touched before its time, so it is not
        // waited for: its error shows, and the user may ask for an update again.
        var refreshPending = connection.RefreshRequestedAt is { } refresh
                             && counted.Any(a => (a.SyncedUntil is null || a.SyncedUntil < refresh)
                                                 && (a.RetryAt is null || a.RetryAt <= now));

        var accountError = counted.FirstOrDefault(a => a.LastError is not null) is { } failing
            ? $"{failing.Title}: {failing.LastError}"
            : null;

        return new MonobankStatus(
            TokenInvalid: connection.Status == MonobankConnectionStatus.InvalidToken,
            LastError: connection.LastError ?? accountError,
            HasAccountsInStats: counted.Count > 0,
            UpdatedAt: updatedAt,
            LoadingHistory: counted.Any(a => !a.BackfillDone),
            HistoryMonthsLoaded: monthsLoaded,
            HistoryMonths: historyMonths,
            RefreshExpectedAt: refreshPending && connection.Status == MonobankConnectionStatus.Active
                ? (connection.NextRequestAt > now ? connection.NextRequestAt : now)
                : null);
    }

    private static int MonthsLoaded(BankAccount account, DateTimeOffset now, int historyMonths)
    {
        if (account.BackfillDone)
        {
            return historyMonths;
        }
        if (account.BackfilledFrom is not { } from)
        {
            return 0;
        }
        var months = (int)((now - from).TotalDays / 30.44);
        return Math.Clamp(months, 0, historyMonths);
    }
}
