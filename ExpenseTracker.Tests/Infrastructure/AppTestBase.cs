using System.Collections.Concurrent;
using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using ExpenseTracker.Web.Services.Categorization;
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

/// <summary>The app with its limits on the forms that check passwords and tokens.</summary>
public sealed class RateLimitAppFixture(PostgresServer postgres) : AppFixture(postgres)
{
    protected override IReadOnlyDictionary<string, string?> Settings =>
        new Dictionary<string, string?> { ["RateLimits:Enabled"] = "true" };
}

/// <summary>The app of an owner who closed the registration.</summary>
public sealed class ClosedRegistrationAppFixture(PostgresServer postgres) : AppFixture(postgres)
{
    protected override IReadOnlyDictionary<string, string?> Settings =>
        new Dictionary<string, string?> { ["Registration:Enabled"] = "false" };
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

    public static readonly Guid Cafes = BuiltInCategories.Cafes;
    public static readonly Guid Supermarkets = BuiltInCategories.Supermarkets;
    public static readonly Guid Income = BuiltInCategories.Income;
    public static readonly Guid Transfers = BuiltInCategories.Transfers;
    public static readonly Guid Other = BuiltInCategories.Other;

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

    /// <summary>
    /// A transaction on the user's hryvnia card, stored directly, with an MCC code of its category,
    /// so that categorizing it again keeps the category unless a rule says otherwise.
    /// </summary>
    protected Transaction NewTransaction(
        Guid userId, Guid categoryId, decimal amount, string description = "Покупка", TimeSpan? age = null, string? counterName = null) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        AccountId = CardByUser[userId],
        ExternalId = Guid.NewGuid().ToString("N"),
        Description = description,
        MerchantKey = MerchantText.Normalize(description),
        SearchText = MerchantText.SearchText(description, counterName),
        CounterName = counterName,
        Amount = amount,
        OperationAmount = amount,
        OperationCurrencyCode = BankAccount.Hryvnia,
        Date = App.Time.GetUtcNow() - (age ?? TimeSpan.FromDays(1)),
        MccCode = BuiltInCategories.Find(categoryId)!.MccCodes.FirstOrDefault() is var mcc and > 0 ? mcc : null,
        CategoryId = categoryId,
    };

    /// <summary>Today in Kyiv by the app's clock.</summary>
    protected DateOnly Today => Web.Kyiv.Today(App.Time);

    /// <summary>All the operations, whenever they were made.</summary>
    protected Web.Period AllTime() => Web.Period.Parse(Web.Period.AllTime, null, null, Today, Web.Period.AllTime);

    protected Task<Guid> GroupIdAsync(Guid userId, string name) =>
        App.WithDbAsync(db => db.Groups.Where(g => g.UserId == userId && g.Name == name).Select(g => g.Id).SingleAsync());

    protected Task<Transaction> TransactionAsync(Guid transactionId) =>
        App.WithDbAsync(db => db.Transactions.AsNoTracking().SingleAsync(t => t.Id == transactionId));
}

/// <param name="CardId">The id of the user's hryvnia card in the app's database.</param>
public sealed record TestUser(PageClient Client, Guid Id, string UserName, string MonobankToken, FakeMonobankClient Bank, Guid CardId);
