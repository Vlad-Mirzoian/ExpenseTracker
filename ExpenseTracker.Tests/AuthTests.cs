using System.Net;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class AuthTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Fact]
    public async Task Anonymous_user_is_sent_to_the_login_page()
    {
        var page = await App.CreatePageClient().GetAsync("/");

        Assert.Equal(HttpStatusCode.Redirect, page.Status);
        Assert.Equal("/Auth/Login?ReturnUrl=%2F", page.RedirectPath);
    }

    [Fact]
    public async Task Sign_up_signs_in_and_stores_the_Monobank_token_encrypted()
    {
        var user = await SignUpAsync();

        var page = await user.Client.GetAsync("/Account/Settings");
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains(user.UserName, page.Text);

        var stored = await App.WithDbAsync(db => db.MonobankConnections.Where(c => c.UserId == user.Id).Select(c => c.ProtectedToken).SingleAsync());
        Assert.DoesNotContain(user.MonobankToken, stored);
        var decrypted = await App.WithServiceAsync<MonobankTokenProtector, string>(p => Task.FromResult(p.Unprotect(stored)));
        Assert.Equal(user.MonobankToken, decrypted);
    }

    [Fact]
    public async Task Logins_are_unique_regardless_of_case()
    {
        var existing = await SignUpAsync();
        var client = App.CreatePageClient();

        await client.GetAsync("/Auth/Register");
        var page = await client.PostAsync("/Auth/Register",
            ("Input.UserName", existing.UserName.ToUpperInvariant()),
            ("Input.Password", Password),
            ("Input.ConfirmPassword", Password),
            ("Input.MonobankToken", "another-token-123"));

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains("Цей логін уже зайнятий.", page.ValidationErrors);
    }

    [Theory]
    [InlineData("12345678", "Пароль має містити хоча б одну літеру.")]
    [InlineData("abcdefgh", "Пароль має містити хоча б одну цифру.")]
    [InlineData("abc1", "Пароль має бути від 8 до 128 символів.")]
    public async Task Weak_passwords_are_rejected(string password, string expectedError)
    {
        var client = App.CreatePageClient();

        await client.GetAsync("/Auth/Register");
        var page = await client.PostAsync("/Auth/Register",
            ("Input.UserName", NewUserName()),
            ("Input.Password", password),
            ("Input.ConfirmPassword", password),
            ("Input.MonobankToken", "some-token-12345"));

        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.Contains(expectedError, page.ValidationErrors);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        var user = await SignUpAsync();
        var client = App.CreatePageClient();

        async Task<PageResult> SignInAsync(string password)
        {
            await client.GetAsync("/Auth/Login");
            return await client.PostAsync("/Auth/Login", ("Input.UserName", user.UserName), ("Input.Password", password));
        }

        for (var attempt = 1; attempt < 5; attempt++)
        {
            Assert.Contains("Невірний логін або пароль.", (await SignInAsync("wrong-passw0rd")).ValidationErrors);
        }

        // The fifth failure locks the account at once; then even the right password is refused.
        Assert.Contains((await SignInAsync("wrong-passw0rd")).ValidationErrors, IsLockoutMessage);
        var withRightPassword = await SignInAsync(Password);
        Assert.Equal(HttpStatusCode.OK, withRightPassword.Status);
        Assert.Contains(withRightPassword.ValidationErrors, IsLockoutMessage);

        static bool IsLockoutMessage(string error) => error.StartsWith("Забагато невдалих спроб входу.", StringComparison.Ordinal);
    }

    [Fact]
    public async Task Login_does_not_redirect_to_another_site()
    {
        var user = await SignUpAsync();
        var client = App.CreatePageClient();

        await client.GetAsync("/Auth/Login?returnUrl=https%3A%2F%2Fevil.example%2F");
        var page = await client.PostAsync("/Auth/Login?returnUrl=https%3A%2F%2Fevil.example%2F",
            ("Input.UserName", user.UserName), ("Input.Password", Password));

        Assert.Equal("/", page.RedirectPath);
    }

    [Fact]
    public async Task Sign_out_ends_the_session()
    {
        var user = await SignUpAsync();

        var signOut = await user.Client.PostAsync("/Auth/Logout");
        Assert.Equal("/Auth/Login", signOut.RedirectPath);

        var page = await user.Client.GetAsync("/Account/Settings");
        Assert.Equal(HttpStatusCode.Redirect, page.Status);
    }

    [Fact]
    public async Task After_the_session_ends_htmx_reloads_the_page_instead_of_showing_the_sign_in_page_in_a_part()
    {
        var user = await SignUpAsync();
        await user.Client.PostAsync("/Auth/Logout");

        // The sync status asks on its own; the reloaded page then goes to the sign-in page.
        var poll = await user.Client.GetAsHtmxAsync("/?handler=SyncStatus&waited=true");
        Assert.Equal(HttpStatusCode.Unauthorized, poll.Status);
        Assert.Equal("true", poll.Htmx["HX-Refresh"]);
        Assert.Empty(poll.Text.Trim());

        var page = await user.Client.GetAsync("/?period=all");
        Assert.Equal(HttpStatusCode.Redirect, page.Status);
        Assert.StartsWith("/Auth/Login", page.RedirectPath);
    }

    [Fact]
    public async Task Sign_out_needs_a_POST_with_an_antiforgery_token()
    {
        var user = await SignUpAsync();

        var get = await user.Client.GetAsync("/Auth/Logout");
        Assert.Equal("/", get.RedirectPath);

        var settings = await user.Client.GetAsync("/Account/Settings");
        Assert.Equal(HttpStatusCode.OK, settings.Status);
    }
}
