using System.Net;
using ExpenseTracker.Tests.Infrastructure;

namespace ExpenseTracker.Tests;

public sealed class SettingsTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    private const string NewPassword = "N3wPassword!";

    [Fact]
    public async Task Changing_the_password_ends_other_sessions_but_keeps_this_one()
    {
        var user = await SignUpAsync();
        var otherSession = await SignInAsync(user.UserName);

        var result = await user.Client.PostAsync("/Account/Settings?handler=ChangePassword",
            ("ChangePassword.CurrentPassword", Password),
            ("ChangePassword.NewPassword", NewPassword),
            ("ChangePassword.ConfirmPassword", NewPassword));

        Assert.Equal("/Account/Settings", result.RedirectPath);
        Assert.Equal("Пароль змінено.", (await user.Client.FollowAsync(result)).SuccessMessage);
        // The stamp is checked once more than ValidationInterval (zero here) has passed since the
        // cookie was issued; the cookie keeps whole seconds and the fake clock stands still.
        App.Time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Redirect, (await otherSession.GetAsync("/Account/Settings")).Status);

        var signIn = App.CreatePageClient();
        await signIn.GetAsync("/Auth/Login");
        var withOldPassword = await signIn.PostAsync("/Auth/Login", ("Input.UserName", user.UserName), ("Input.Password", Password));
        Assert.Equal(HttpStatusCode.OK, withOldPassword.Status);
        await SignInAsync(user.UserName, NewPassword);
    }

    [Fact]
    public async Task Wrong_current_password_changes_nothing()
    {
        var user = await SignUpAsync();

        var result = await user.Client.PostAsync("/Account/Settings?handler=ChangePassword",
            ("ChangePassword.CurrentPassword", "not-my-passw0rd"),
            ("ChangePassword.NewPassword", NewPassword),
            ("ChangePassword.ConfirmPassword", NewPassword));

        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Contains("Невірний поточний пароль.", result.ValidationErrors);
        await SignInAsync(user.UserName, Password);
    }

    [Fact]
    public async Task Changing_the_login_replaces_the_old_one()
    {
        var user = await SignUpAsync();
        var newName = NewUserName();

        var result = await user.Client.PostAsync("/Account/Settings?handler=ChangeLogin",
            ("ChangeLogin.NewUserName", newName),
            ("ChangeLogin.CurrentPassword", Password));

        Assert.Equal("/Account/Settings", result.RedirectPath);
        var page = await user.Client.FollowAsync(result);
        Assert.Equal("Логін змінено.", page.SuccessMessage);
        Assert.Contains(newName, page.Text);

        var signIn = App.CreatePageClient();
        await signIn.GetAsync("/Auth/Login");
        var withOldLogin = await signIn.PostAsync("/Auth/Login", ("Input.UserName", user.UserName), ("Input.Password", Password));
        Assert.Equal(HttpStatusCode.OK, withOldLogin.Status);
        await SignInAsync(newName);
    }

    [Fact]
    public async Task A_taken_login_is_refused()
    {
        var first = await SignUpAsync();
        var second = await SignUpAsync();

        var result = await second.Client.PostAsync("/Account/Settings?handler=ChangeLogin",
            ("ChangeLogin.NewUserName", first.UserName),
            ("ChangeLogin.CurrentPassword", Password));

        Assert.Equal(HttpStatusCode.OK, result.Status);
        Assert.Contains("Цей логін уже зайнятий.", result.ValidationErrors);
    }
}
