using System.Net;
using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Security;

namespace ExpenseTracker.Tests;

public sealed class SecurityHeadersTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Theory]
    [InlineData("/Auth/Login")]
    [InlineData("/health")]
    [InlineData("/no-such-page")]
    public async Task Every_response_carries_the_security_headers(string path)
    {
        using var client = App.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

        using var response = await client.GetAsync(path);

        var headers = response.Headers;
        Assert.Equal(SecurityHeaders.ContentSecurityPolicy, Assert.Single(headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(headers.GetValues("X-Frame-Options")));
        Assert.Equal("same-origin", Assert.Single(headers.GetValues("Referrer-Policy")));
        Assert.Equal(SecurityHeaders.PermissionsPolicy, Assert.Single(headers.GetValues("Permissions-Policy")));
        Assert.False(headers.Contains("Server"));
    }

    [Fact]
    public async Task Pages_load_scripts_styles_and_fonts_from_the_app_only()
    {
        var user = await SignUpAsync();
        var anonymous = App.CreatePageClient();
        var pages = new[]
        {
            await user.Client.GetAsync("/"),
            await user.Client.GetAsync($"/Transactions?categoryId={Cafes}"),
            await user.Client.GetAsync("/Account/Settings"),
            await anonymous.GetAsync("/Auth/Login"),
            await anonymous.GetAsync("/Auth/Register"),
        };

        foreach (var page in pages)
        {
            Assert.Equal(HttpStatusCode.OK, page.Status);
            var urls = page.Document.QuerySelectorAll("script[src], link[href]")
                .Select(e => e.GetAttribute("src") ?? e.GetAttribute("href")!)
                .ToList();

            Assert.NotEmpty(urls);
            Assert.All(urls, url => Assert.StartsWith("/", url));
            Assert.DoesNotContain(urls, url => url.StartsWith("//", StringComparison.Ordinal));
            // The CSP forbids inline code: scripts with a body are data only.
            Assert.All(page.Document.QuerySelectorAll("script:not([src])"), script => Assert.Equal("application/json", script.GetAttribute("type")));
            Assert.Empty(page.Document.QuerySelectorAll("[style]"));
        }
    }

    [Fact]
    public async Task Htmx_requests_send_the_antiforgery_token_in_a_header()
    {
        var user = await SignUpAsync();
        await user.Client.GetAsync("/");

        var withHeader = await user.Client.PostAsHtmxAsync("/?handler=Refresh");
        Assert.Equal(HttpStatusCode.Redirect, withHeader.Status);

        using var client = App.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        using var forged = new HttpRequestMessage(HttpMethod.Post, "/Auth/Logout");
        forged.Headers.Add("HX-Request", "true");
        forged.Headers.Add(AntiforgerySetup.HeaderName, "not-a-token");
        using var response = await client.SendAsync(forged);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
