using System.Net;
using ExpenseTracker.Tests.Infrastructure;

namespace ExpenseTracker.Tests;

/// <summary>
/// One test on purpose: the limits count per client address, and the test server has one, so
/// separate tests would use up each other's attempts.
/// </summary>
public sealed class RateLimitTests(RateLimitAppFixture fixture) : AppTestBase(fixture), IClassFixture<RateLimitAppFixture>
{
    [Fact]
    public async Task Forms_that_check_passwords_and_tokens_stop_after_a_few_attempts()
    {
        // Sign-up: 5 in 10 minutes, this one included.
        var user = await SignUpAsync();
        var visitor = App.CreatePageClient();
        await visitor.GetAsync("/Auth/Register");
        for (var attempt = 2; attempt <= 5; attempt++)
        {
            var refused = await visitor.PostAsync("/Auth/Register",
                ("Input.UserName", NewUserName()), ("Input.Password", Password), ("Input.ConfirmPassword", "other"), ("Input.MonobankToken", NewToken()));
            Assert.Equal(HttpStatusCode.OK, refused.Status);
        }
        await AssertTooManyAsync(await visitor.PostAsync("/Auth/Register",
            ("Input.UserName", NewUserName()), ("Input.Password", Password), ("Input.ConfirmPassword", Password), ("Input.MonobankToken", NewToken())));
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/Auth/Register")).Status);

        // Sign-in: 10 a minute, for any user name.
        await visitor.GetAsync("/Auth/Login");
        for (var attempt = 1; attempt <= 10; attempt++)
        {
            var wrong = await visitor.PostAsync("/Auth/Login", ("Input.UserName", NewUserName()), ("Input.Password", "wrong-password1"));
            Assert.Equal("Невірний логін або пароль.", wrong.ValidationErrors.Single());
        }
        await AssertTooManyAsync(await visitor.PostAsync("/Auth/Login", ("Input.UserName", user.UserName), ("Input.Password", Password)));

        // Settings: 5 password or token checks in 10 minutes; choosing accounts is not counted.
        await user.Client.GetAsync("/Account/Settings");
        for (var attempt = 1; attempt <= 4; attempt++)
        {
            var wrong = await user.Client.PostAsync("/Account/Settings?handler=ChangePassword",
                ("ChangePassword.CurrentPassword", "wrong-password1"), ("ChangePassword.NewPassword", "NewPassw0rd1"), ("ChangePassword.ConfirmPassword", "NewPassw0rd1"));
            Assert.Equal(HttpStatusCode.OK, wrong.Status);
        }
        // Razor Pages runs the first of repeated handlers, in any case: it counts all the same.
        var repeated = await user.Client.PostAsync("/Account/Settings?handler=changetoken&handler=SaveAccounts", ("ChangeToken.NewToken", NewToken()));
        Assert.Contains("Monobank не прийняв цей токен. Перевірте, що його скопійовано повністю.", repeated.ValidationErrors);
        await AssertTooManyAsync(await user.Client.PostAsync("/Account/Settings?handler=ChangeToken", ("ChangeToken.NewToken", NewToken())));
        var accounts = await user.Client.PostAsync("/Account/Settings?handler=SaveAccounts", ("includedAccountIds", user.CardId.ToString()));
        Assert.Equal(HttpStatusCode.Redirect, accounts.Status);
    }

    private static Task AssertTooManyAsync(PageResult page)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, page.Status);
        Assert.Equal("Забагато спроб", page.Document.QuerySelector("h1")?.TextContent.Trim());
        Assert.Matches(@"^Спробуйте знову через \d+ хв\.$", page.Document.QuerySelector("h1 + p")?.TextContent.Trim());
        return Task.CompletedTask;
    }
}

public sealed class ClientKeyTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    public void Addresses_of_one_client_share_a_limit(string address, string key) =>
        Assert.Equal(key, ExpenseTracker.Web.Security.RateLimits.ClientKey(IPAddress.Parse(address)));
}

public sealed class ClosedRegistrationTests(ClosedRegistrationAppFixture fixture) : AppTestBase(fixture), IClassFixture<ClosedRegistrationAppFixture>
{
    [Fact]
    public async Task With_registration_off_nobody_can_sign_up()
    {
        var visitor = App.CreatePageClient();
        var form = await visitor.GetAsync("/Auth/Register");
        Assert.NotNull(form.Document.QuerySelector("[data-registration-closed]"));
        Assert.Null(form.Document.QuerySelector("form input[name='Input.UserName']"));
        Assert.Null((await visitor.GetAsync("/Auth/Login")).Document.QuerySelector("a[href='/Auth/Register']"));

        var userName = NewUserName();
        var post = await visitor.PostAsync("/Auth/Register",
            ("Input.UserName", userName), ("Input.Password", Password), ("Input.ConfirmPassword", Password), ("Input.MonobankToken", NewToken()));

        Assert.Equal(HttpStatusCode.Forbidden, post.Status);
        Assert.Equal(0, await App.WithDbAsync(db => Task.FromResult(db.Users.Count(u => u.UserName == userName))));
    }
}
