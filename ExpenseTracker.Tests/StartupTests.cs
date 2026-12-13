using ExpenseTracker.Web;
using ExpenseTracker.Web.Services.Demo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ExpenseTracker.Tests;

public sealed class StartupTests
{
    [Fact]
    public void Without_a_connection_string_the_app_stops_with_a_clear_message()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "");
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(DatabaseOptions.MissingConnectionStringMessage, error.ToString());
    }

    [Fact]
    public void The_demo_mode_runs_only_in_Development()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:DefaultConnection", "Host=localhost;Database=unused");
            builder.UseSetting(DemoMode.EnabledKey, "true");
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(DemoMode.OnlyInDevelopmentMessage, error.ToString());
    }
}
