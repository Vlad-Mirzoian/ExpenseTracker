using System.Collections.Concurrent;
using ExpenseTracker.Data.Model;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests.Infrastructure;

/// <summary>
/// Creates the app on a fresh database once per test class.
/// </summary>
public class AppFixture(PostgresServer postgres) : IAsyncLifetime
{
    public AppFactory App { get; private set; } = null!;

    protected virtual IReadOnlyDictionary<string, string?>? Settings => null;

    protected virtual bool RunWorker => false;

    protected virtual string Environment => "Testing";

    protected virtual bool FakeBank => true;

    public async ValueTask InitializeAsync() =>
        App = new AppFactory(await postgres.CreateDatabaseAsync(), Settings, RunWorker, Environment, FakeBank);

    public async ValueTask DisposeAsync() => await App.DisposeAsync();
}

/// <summary>The app with webhooks on: Monobank:PublicBaseUrl points at the test server.</summary>
public sealed class WebhookAppFixture(PostgresServer postgres) : AppFixture(postgres)
{
    public const string PublicBaseUrl = "https://localhost/";

    protected override IReadOnlyDictionary<string, string?> Settings =>
        new Dictionary<string, string?> { ["Monobank:PublicBaseUrl"] = PublicBaseUrl };
}

/// <summary>The demo mode: Development, the demo bank instead of the fake one, and the demo user.</summary>
public sealed class DemoAppFixture(PostgresServer postgres) : AppFixture(postgres)
{
    protected override IReadOnlyDictionary<string, string?> Settings =>
        new Dictionary<string, string?> { ["Demo:Enabled"] = "true" };

    protected override string Environment => "Development";

    protected override bool FakeBank => false;
}

/// <summary>The app with the real background worker running on the fake clock.</summary>
public sealed class WorkerAppFixture(PostgresServer postgres) : AppFixture(postgres)
{
    protected override bool RunWorker => true;
}

/// <summary>
/// Tests of one class share the app and the database, so each test signs up its own user.
/// </summary>
public abstract class AppTestBase(AppFixture fixture)
{
    public const string Password = "Passw0rd123";

    public static readonly Guid Cafes = new("c1b15d7e-0b6f-4d19-9d8c-b0c8722277d0");
    public static readonly Guid Supermarkets = new("a25a42f4-88b3-4006-b0c3-2c7a15a358e7");
    public static readonly Guid Income = new("86cdeb09-ae28-4a8f-9006-24ce4c44419f");

    private static readonly ConcurrentDictionary<Guid, Guid> CardByUser = new();

    protected AppFactory App => fixture.App;

    protected static string NewUserName() => "u" + Guid.NewGuid().ToString("N")[..12];

    protected static string NewToken() => "token-" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// Registers a user whose token the fake bank knows (with one hryvnia card unless
    /// <paramref name="bank"/> adds more) and returns a client signed in as them.
    /// </summary>
    protected async Task<TestUser> SignUpAsync(string? monobankToken = null, Action<FakeMonobankClient>? bank = null)
    {
        var token = monobankToken ?? NewToken();
        var bankClient = App.Monobank.FindClient(token) ?? App.Monobank.AddClient(token);
        bank?.Invoke(bankClient);

        var client = App.CreatePageClient();
        var userName = NewUserName();
        await client.GetAsync("/Auth/Register");
        var result = await client.PostAsync("/Auth/Register",
            ("Input.UserName", userName),
            ("Input.Password", Password),
            ("Input.ConfirmPassword", Password),
            ("Input.MonobankToken", token));
        Assert.True(result.RedirectPath == "/", string.Join(" | ", result.ValidationErrors));

        // The antiforgery token is bound to the user: load a signed-in page before posting forms.
        await client.GetAsync("/Account/Settings");

        var userId = await App.WithDbAsync(db => db.Users.Where(u => u.UserName == userName).Select(u => u.Id).SingleAsync());
        var cardExternalId = bankClient.Card.Id;
        var cardId = await App.WithDbAsync(db => db.BankAccounts
            .Where(a => a.UserId == userId && a.ExternalId == cardExternalId)
            .Select(a => a.Id)
            .SingleAsync());
        CardByUser[userId] = cardId;
        return new TestUser(client, userId, userName, token, bankClient, cardId);
    }

    /// <summary>Signs in an existing user with a new client.</summary>
    protected async Task<PageClient> SignInAsync(string userName, string password = Password)
    {
        var client = App.CreatePageClient();
        await client.GetAsync("/Auth/Login");
        var result = await client.PostAsync("/Auth/Login", ("Input.UserName", userName), ("Input.Password", password));
        Assert.Equal("/", result.RedirectPath);
        await client.GetAsync("/Account/Settings");
        return client;
    }

    protected Task AddTransactionsAsync(params Transaction[] transactions) =>
        App.WithDbAsync(async db =>
        {
            db.Transactions.AddRange(transactions);
            await db.SaveChangesAsync();
        });

    /// <summary>A transaction on the user's hryvnia card, stored directly.</summary>
    protected Transaction NewTransaction(Guid userId, Guid categoryId, decimal amount, string description = "Покупка", TimeSpan? age = null) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        AccountId = CardByUser[userId],
        ExternalId = Guid.NewGuid().ToString("N"),
        Description = description,
        Amount = amount,
        OperationAmount = amount,
        OperationCurrencyCode = BankAccount.Hryvnia,
        Date = App.Time.GetUtcNow() - (age ?? TimeSpan.FromDays(1)),
        CategoryId = categoryId,
    };

    protected Task<Guid> CategoryIdAsync(Guid userId, string name) =>
        App.WithDbAsync(db => db.Categories.Where(c => c.UserId == userId && c.Name == name).Select(c => c.Id).SingleAsync());
}

/// <param name="CardId">The id of the user's hryvnia card in the app's database.</param>
public sealed record TestUser(PageClient Client, Guid Id, string UserName, string MonobankToken, FakeMonobankClient Bank, Guid CardId);
