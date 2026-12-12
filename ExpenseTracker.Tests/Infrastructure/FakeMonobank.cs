using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ExpenseTracker.Web.Services.Monobank;

namespace ExpenseTracker.Tests.Infrastructure;

public sealed record MonobankRequest(DateTimeOffset Time, HttpMethod Method, string Path, string? Token, HttpStatusCode Status)
{
    public bool IsStatement => Path.StartsWith("/personal/statement/", StringComparison.Ordinal);

    /// <summary>The account of a statement request.</summary>
    public string? Account => IsStatement ? Path.Split('/')[3] : null;
}

/// <summary>
/// A small Monobank: clients with cards and jars, statements by time window, and the rules the
/// app must respect. One request per 60 seconds per token (by the fake clock), else 429; windows
/// of at most 31 days + 1 hour, else 400; at most 500 operations per answer, newest first; a
/// webhook address is checked with a GET before it is accepted.
/// </summary>
public sealed class FakeMonobank(TimeProvider clock) : HttpMessageHandler
{
    public static readonly TimeSpan RateLimit = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan MaxWindow = TimeSpan.FromSeconds(2_682_000);
    public const int MaxItems = 500;

    private readonly Lock sync = new();
    private readonly List<MonobankRequest> requests = [];
    private readonly Dictionary<string, FakeMonobankClient> clients = [];
    private readonly Dictionary<string, DateTimeOffset> lastRequestAt = [];
    private readonly HashSet<string> revokedTokens = [];

    /// <summary>Answers instead of the bank when it returns a response; may throw to simulate a network error or a bug.</summary>
    public Func<HttpRequestMessage, HttpResponseMessage?>? Override { get; set; }

    /// <summary>How the bank checks a webhook address (the app sets it to call itself).</summary>
    public Func<Uri, Task<HttpStatusCode>>? CheckWebhookUrl { get; set; }

    public FakeMonobankClient AddClient(string token, string name = "Тестовий Клієнт", bool withCard = true)
    {
        var client = new FakeMonobankClient(name);
        if (withCard)
        {
            client.AddCard();
        }
        return AddClient(token, client);
    }

    /// <summary>Gives a client another token (e.g. after the user made a new one).</summary>
    public FakeMonobankClient AddClient(string token, FakeMonobankClient client)
    {
        lock (sync)
        {
            clients[token] = client;
        }
        return client;
    }

    /// <summary>The token no longer works: every request with it gets 403 «Unknown 'X-Token'».</summary>
    public void RevokeToken(string token)
    {
        lock (sync)
        {
            revokedTokens.Add(token);
        }
    }

    public FakeMonobankClient? FindClient(string token)
    {
        lock (sync)
        {
            return clients.GetValueOrDefault(token);
        }
    }

    public IReadOnlyList<MonobankRequest> RequestsWithToken(string token)
    {
        lock (sync)
        {
            return requests.Where(r => r.Token == token).ToList();
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = request.Headers.TryGetValues("X-Token", out var values) ? values.Single() : null;
        var now = clock.GetUtcNow();
        HttpResponseMessage response;
        try
        {
            response = Override?.Invoke(request) ?? await HandleAsync(request, token, now);
        }
        catch (Exception)
        {
            Record(request, token, now, 0);
            throw;
        }
        Record(request, token, now, response.StatusCode);
        return response;
    }

    // The same instance serves every HttpClient the factory creates; nothing to release.
    protected override void Dispose(bool disposing)
    {
    }

    private void Record(HttpRequestMessage request, string? token, DateTimeOffset now, HttpStatusCode status)
    {
        lock (sync)
        {
            requests.Add(new MonobankRequest(now, request.Method, request.RequestUri!.AbsolutePath, token, status));
        }
    }

    private async Task<HttpResponseMessage> HandleAsync(HttpRequestMessage request, string? token, DateTimeOffset now)
    {
        FakeMonobankClient? client;
        lock (sync)
        {
            if (token is null || !clients.TryGetValue(token, out client) || revokedTokens.Contains(token))
            {
                return Error(HttpStatusCode.Forbidden, "Unknown 'X-Token'");
            }
            if (lastRequestAt.TryGetValue(token, out var last) && now - last < RateLimit)
            {
                return Error(HttpStatusCode.TooManyRequests, "Too many requests");
            }
            lastRequestAt[token] = now;
        }

        var path = request.RequestUri!.AbsolutePath;
        if (request.Method == HttpMethod.Get && path == "/personal/client-info")
        {
            return Json(client.ClientInfo());
        }
        if (request.Method == HttpMethod.Post && path == "/personal/webhook")
        {
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>();
            var url = new Uri(body.GetProperty("webHookUrl").GetString()!);
            if (CheckWebhookUrl is null || await CheckWebhookUrl(url) != HttpStatusCode.OK)
            {
                return Error(HttpStatusCode.BadRequest, "Webhook URL check failed");
            }
            client.WebHookUrl = url.AbsoluteUri;
            return Json(new { status = "ok" });
        }
        if (request.Method == HttpMethod.Get && path.StartsWith("/personal/statement/", StringComparison.Ordinal))
        {
            var parts = path.Split('/');
            var from = DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[4], CultureInfo.InvariantCulture));
            var to = DateTimeOffset.FromUnixTimeSeconds(long.Parse(parts[5], CultureInfo.InvariantCulture));
            if (to - from > MaxWindow || to < from)
            {
                return Error(HttpStatusCode.BadRequest, "Period must be no more than 31 days");
            }
            var account = client.FindAccount(parts[3]);
            if (account is null)
            {
                return Error(HttpStatusCode.BadRequest, "Invalid account");
            }
            return Json(account.Statement(from, to, MaxItems));
        }
        return Error(HttpStatusCode.NotFound, "Unknown method");
    }

    public static HttpResponseMessage Error(HttpStatusCode status, string description) =>
        Json(new { errorDescription = description }, status);

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body, JsonSerializerOptions.Web), Encoding.UTF8, "application/json") };
}

public sealed class FakeMonobankClient(string name)
{
    private readonly Lock sync = new();
    private readonly List<FakeMonobankAccount> accounts = [];

    public string ClientId { get; } = Guid.NewGuid().ToString("N")[..10];

    public string Name { get; } = name;

    public string? WebHookUrl { get; set; }

    public FakeMonobankAccount Card => Accounts.First(a => !a.IsJar);

    public IReadOnlyList<FakeMonobankAccount> Accounts
    {
        get
        {
            lock (sync)
            {
                return accounts.ToList();
            }
        }
    }

    public FakeMonobankAccount AddCard(int currencyCode = 980, string type = "black") =>
        Add(new FakeMonobankAccount(isJar: false, currencyCode, type, title: null));

    public FakeMonobankAccount AddJar(string title, int currencyCode = 980) =>
        Add(new FakeMonobankAccount(isJar: true, currencyCode, type: null, title));

    internal FakeMonobankAccount? FindAccount(string id) =>
        Accounts.FirstOrDefault(a => a.Id == id) ?? (id == "0" ? Card : null);

    internal object ClientInfo() => new
    {
        clientId = ClientId,
        name = Name,
        webHookUrl = WebHookUrl ?? string.Empty,
        permissions = "psfj",
        accounts = Accounts.Where(a => !a.IsJar).Select(a => new
        {
            id = a.Id,
            sendId = "send" + a.Id,
            balance = 100_000_00,
            creditLimit = 0,
            type = a.Type,
            currencyCode = a.CurrencyCode,
            cashbackType = "UAH",
            maskedPan = new[] { "537541******" + a.Last4 },
            iban = a.Iban,
        }),
        jars = Accounts.Where(a => a.IsJar).Select(a => new
        {
            id = a.Id,
            sendId = "send" + a.Id,
            title = a.Title,
            description = a.Title,
            currencyCode = a.CurrencyCode,
            balance = 0,
            goal = 1_000_000,
        }),
    };

    private FakeMonobankAccount Add(FakeMonobankAccount account)
    {
        lock (sync)
        {
            accounts.Add(account);
        }
        return account;
    }
}

public sealed class FakeMonobankAccount(bool isJar, int currencyCode, string? type, string? title)
{
    private static int counter = 1000;
    private readonly Lock sync = new();
    private readonly List<MonobankStatementItem> operations = [];

    public string Id { get; } = "acc" + Guid.NewGuid().ToString("N")[..12];

    public string Last4 { get; } = Interlocked.Increment(ref counter).ToString(CultureInfo.InvariantCulture);

    public string Iban => "UA733220010000026201234" + Last4;

    public bool IsJar { get; } = isJar;

    public int CurrencyCode { get; } = currencyCode;

    public string? Type { get; } = type;

    public string? Title { get; } = title;

    public IReadOnlyList<MonobankStatementItem> Operations
    {
        get
        {
            lock (sync)
            {
                return operations.ToList();
            }
        }
    }

    /// <param name="amount">Kopiyky; negative for an expense.</param>
    /// <param name="counterIban">The other side of a transfer.</param>
    public MonobankStatementItem AddOperation(
        DateTimeOffset time, long amount, int mcc = 5411, string description = "Покупка", bool hold = false, string? id = null,
        string? counterIban = null)
    {
        return Add(Item(id ?? "op" + Guid.NewGuid().ToString("N")[..16], time, amount, mcc, description, hold, counterIban));
    }

    /// <summary>Adds an operation built by the test, e.g. with a comment or a counterparty.</summary>
    public MonobankStatementItem Add(MonobankStatementItem item)
    {
        lock (sync)
        {
            operations.Add(item);
        }
        return item;
    }

    /// <summary>Replaces an operation with the same id, e.g. a hold that became final.</summary>
    public MonobankStatementItem Replace(string id, long amount, string description, bool hold)
    {
        lock (sync)
        {
            var index = operations.FindIndex(o => o.Id == id);
            var old = operations[index];
            var item = Item(id, DateTimeOffset.FromUnixTimeSeconds(old.Time), amount, old.Mcc, description, hold, old.CounterIban);
            operations[index] = item;
            return item;
        }
    }

    /// <summary>The operation is no longer listed, e.g. a hold the bank released.</summary>
    public void Remove(string id)
    {
        lock (sync)
        {
            operations.RemoveAll(o => o.Id == id);
        }
    }

    internal IReadOnlyList<MonobankStatementItem> Statement(DateTimeOffset from, DateTimeOffset to, int maxItems)
    {
        var fromSeconds = from.ToUnixTimeSeconds();
        var toSeconds = to.ToUnixTimeSeconds();
        lock (sync)
        {
            return operations
                .Where(o => o.Time >= fromSeconds && o.Time <= toSeconds)
                .OrderByDescending(o => o.Time)
                .Take(maxItems)
                .ToList();
        }
    }

    public static MonobankStatementItem Item(
        string id, DateTimeOffset time, long amount, int mcc, string description, bool hold, string? counterIban = null) => new()
    {
        CounterIban = counterIban,
        Id = id,
        Time = time.ToUnixTimeSeconds(),
        Description = description,
        Mcc = mcc,
        OriginalMcc = mcc,
        Hold = hold,
        Amount = amount,
        OperationAmount = amount,
        CurrencyCode = 980,
        Balance = 100_000_00,
    };
}
