using System.Net;
using ExpenseTracker.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class AccountDataTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Fact]
    public async Task One_can_sign_up_without_a_token_and_connect_Monobank_later()
    {
        var (client, userId) = await SignUpWithoutTokenAsync();

        Assert.NotNull((await client.GetAsync("/")).Document.QuerySelector("[data-connect-monobank]"));
        var settings = await client.GetAsync("/Account/Settings");
        Assert.NotNull(settings.MonobankText("not-connected"));

        var token = NewToken();
        App.Monobank.AddClient(token);
        var connect = await client.PostAsync("/Account/Settings?handler=ConnectMonobank", ("ConnectMonobank.Token", token));

        Assert.Equal("/Account/Settings", connect.RedirectPath);
        Assert.StartsWith("Monobank підключено.", (await client.FollowAsync(connect)).SuccessMessage);
        Assert.Equal(1, await App.WithDbAsync(db => db.BankAccounts.CountAsync(a => a.UserId == userId)));
        Assert.Null((await client.GetAsync("/")).Document.QuerySelector("[data-connect-monobank]"));
    }

    [Fact]
    public async Task A_Monobank_account_of_another_user_cannot_be_connected()
    {
        var owner = await SignUpAsync();
        var (client, userId) = await SignUpWithoutTokenAsync();
        App.Time.Advance(TimeSpan.FromMinutes(1));

        var connect = await client.PostAsync("/Account/Settings?handler=ConnectMonobank", ("ConnectMonobank.Token", owner.MonobankToken));

        Assert.Equal(HttpStatusCode.OK, connect.Status);
        Assert.Contains("Цей рахунок Monobank уже підключено до іншого облікового запису.", connect.ValidationErrors);
        Assert.False(await App.WithDbAsync(db => db.MonobankConnections.AnyAsync(c => c.UserId == userId)));
    }

    [Fact]
    public async Task Disconnecting_deletes_accounts_and_operations_but_keeps_groups_and_rules()
    {
        var user = await SignUpAsync();
        var stranger = await SignUpAsync();
        await AddTransactionsAsync(NewTransaction(user.Id, Cafes, -60m, "Lavazza"), NewTransaction(stranger.Id, Cafes, -10m));
        await AddGroupAndRuleAsync(user);
        await user.Client.GetAsync("/Account/Settings");

        var wrong = await user.Client.PostAsync("/Account/Settings?handler=DisconnectMonobank", ("DisconnectMonobank.Password", "not-my-passw0rd"));
        Assert.Contains("Невірний поточний пароль.", wrong.ValidationErrors);
        Assert.Equal(1, await App.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == user.Id)));

        var result = await user.Client.PostAsync("/Account/Settings?handler=DisconnectMonobank", ("DisconnectMonobank.Password", Password));

        Assert.Equal("/Account/Settings", result.RedirectPath);
        var page = await user.Client.FollowAsync(result);
        Assert.StartsWith("Monobank відключено", page.SuccessMessage);
        Assert.NotNull(page.MonobankText("not-connected"));
        Assert.Equal((0, 0, 0, 1, 1), await App.WithDbAsync(async db => (
            await db.MonobankConnections.CountAsync(c => c.UserId == user.Id),
            await db.BankAccounts.CountAsync(a => a.UserId == user.Id),
            await db.Transactions.CountAsync(t => t.UserId == user.Id),
            await db.Groups.CountAsync(g => g.UserId == user.Id),
            await db.CategoryRules.CountAsync(r => r.UserId == user.Id))));
        Assert.Equal(1, await App.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == stranger.Id)));

        // The same Monobank account can be connected again.
        App.Time.Advance(TimeSpan.FromMinutes(1));
        var again = await user.Client.PostAsync("/Account/Settings?handler=ConnectMonobank", ("ConnectMonobank.Token", user.MonobankToken));
        Assert.Equal("/Account/Settings", again.RedirectPath);
    }

    [Fact]
    public async Task Deleting_the_account_deletes_all_its_data_and_ends_its_sessions()
    {
        var user = await SignUpAsync();
        var stranger = await SignUpAsync();
        var otherSession = await SignInAsync(user.UserName);
        await AddTransactionsAsync(NewTransaction(user.Id, Cafes, -60m, "Lavazza"), NewTransaction(stranger.Id, Cafes, -10m));
        await AddGroupAndRuleAsync(user);
        await user.Client.GetAsync("/Account/Settings");

        var wrong = await user.Client.PostAsync("/Account/Settings?handler=DeleteAccount", ("DeleteAccount.Password", "not-my-passw0rd"));
        Assert.Contains("Невірний поточний пароль.", wrong.ValidationErrors);
        Assert.True(await App.WithDbAsync(db => db.Users.AnyAsync(u => u.Id == user.Id)));

        var result = await user.Client.PostAsync("/Account/Settings?handler=DeleteAccount", ("DeleteAccount.Password", Password));

        Assert.Equal("/Auth/Login", result.RedirectPath);
        Assert.Equal("Обліковий запис і всі його дані видалено.", (await user.Client.FollowAsync(result)).SuccessMessage);
        Assert.Equal((0, 0, 0, 0, 0, 0), await App.WithDbAsync(async db => (
            await db.Users.CountAsync(u => u.Id == user.Id),
            await db.MonobankConnections.CountAsync(c => c.UserId == user.Id),
            await db.BankAccounts.CountAsync(a => a.UserId == user.Id),
            await db.Transactions.CountAsync(t => t.UserId == user.Id),
            await db.Groups.CountAsync(g => g.UserId == user.Id),
            await db.CategoryRules.CountAsync(r => r.UserId == user.Id))));
        Assert.Equal(1, await App.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == stranger.Id)));

        Assert.Equal(HttpStatusCode.Redirect, (await user.Client.GetAsync("/")).Status);
        App.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Redirect, (await otherSession.GetAsync("/Account/Settings")).Status);
        var signIn = App.CreatePageClient();
        await signIn.GetAsync("/Auth/Login");
        var withOldPassword = await signIn.PostAsync("/Auth/Login", ("Input.UserName", user.UserName), ("Input.Password", Password));
        Assert.Contains("Невірний логін або пароль.", withOldPassword.ValidationErrors);
    }

    private async Task<(PageClient Client, Guid UserId)> SignUpWithoutTokenAsync()
    {
        var client = App.CreatePageClient();
        await client.GetAsync("/Auth/Register");
        var userName = NewUserName();
        var signUp = await client.PostAsync("/Auth/Register",
            ("Input.UserName", userName), ("Input.Password", Password), ("Input.ConfirmPassword", Password), ("Input.MonobankToken", ""));
        Assert.Equal("/", signUp.RedirectPath);
        await client.GetAsync("/Account/Settings");
        var userId = await App.WithDbAsync(db => db.Users.Where(u => u.UserName == userName).Select(u => u.Id).SingleAsync());
        return (client, userId);
    }

    private async Task AddGroupAndRuleAsync(TestUser user)
    {
        await user.Client.GetAsync("/Rules");
        await user.Client.PostAsync("/Groups?handler=Create", ("name", "Кава"), ("categoryIds", Cafes.ToString()));
        await user.Client.PostAsync("/Rules?handler=Create", ("text", "lavazza"), ("match", "Contains"), ("categoryId", Cafes.ToString()));
        Assert.Equal((1, 1), await App.WithDbAsync(async db => (
            await db.Groups.CountAsync(g => g.UserId == user.Id),
            await db.CategoryRules.CountAsync(r => r.UserId == user.Id))));
    }
}
