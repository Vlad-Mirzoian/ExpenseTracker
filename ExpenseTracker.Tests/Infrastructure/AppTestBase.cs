using ExpenseTracker.Data;
using ExpenseTracker.Data.Model;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests.Infrastructure;

/// <summary>
/// Creates the app on a fresh database once per test class.
/// </summary>
public sealed class AppFixture(PostgresServer postgres) : IAsyncLifetime
{
    public AppFactory App { get; private set; } = null!;

    public async ValueTask InitializeAsync() => App = new AppFactory(await postgres.CreateDatabaseAsync());

    public async ValueTask DisposeAsync() => await App.DisposeAsync();
}

/// <summary>
/// Tests of one class share the app and the database, so each test signs up its own user.
/// </summary>
public abstract class AppTestBase(AppFixture fixture) : IClassFixture<AppFixture>
{
    public const string Password = "Passw0rd123";

    public static readonly Guid Cafes = new("c1b15d7e-0b6f-4d19-9d8c-b0c8722277d0");
    public static readonly Guid Supermarkets = new("a25a42f4-88b3-4006-b0c3-2c7a15a358e7");
    public static readonly Guid Income = new("86cdeb09-ae28-4a8f-9006-24ce4c44419f");

    protected AppFactory App => fixture.App;

    protected static string NewUserName() => "u" + Guid.NewGuid().ToString("N")[..12];

    /// <summary>Registers a user and returns a client signed in as them.</summary>
    protected async Task<TestUser> SignUpAsync(string? monobankToken = null)
    {
        var client = App.CreatePageClient();
        var userName = NewUserName();
        var token = monobankToken ?? "token-" + Guid.NewGuid().ToString("N");

        await client.GetAsync("/Auth/Register");
        var result = await client.PostAsync("/Auth/Register",
            ("Input.UserName", userName),
            ("Input.Password", Password),
            ("Input.ConfirmPassword", Password),
            ("Input.MonobankToken", token));
        Assert.Equal("/", result.RedirectPath);

        // The antiforgery token is bound to the user: load a signed-in page (one that does not
        // call Monobank) before posting forms.
        await client.GetAsync("/Account/Settings");

        var userId = await App.WithDbAsync(db => db.Users.Where(u => u.UserName == userName).Select(u => u.Id).SingleAsync());
        return new TestUser(client, userId, userName, token);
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

    protected Transaction NewTransaction(Guid userId, Guid categoryId, decimal amount, string description = "Покупка", TimeSpan? age = null) => new()
    {
        Id = Guid.CreateVersion7(),
        UserId = userId,
        ExternalId = Guid.NewGuid().ToString("N"),
        Description = description,
        Amount = amount,
        Date = App.Time.GetUtcNow() - (age ?? TimeSpan.FromDays(1)),
        CategoryId = categoryId,
    };

    protected Task<Guid> CategoryIdAsync(Guid userId, string name) =>
        App.WithDbAsync(db => db.Categories.Where(c => c.UserId == userId && c.Name == name).Select(c => c.Id).SingleAsync());
}

public sealed record TestUser(PageClient Client, Guid Id, string UserName, string MonobankToken);
