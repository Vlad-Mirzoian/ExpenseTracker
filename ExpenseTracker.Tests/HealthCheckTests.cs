using System.Net;
using ExpenseTracker.Tests.Infrastructure;

namespace ExpenseTracker.Tests;

public sealed class HealthCheckTests(AppFixture fixture) : AppTestBase(fixture), IClassFixture<AppFixture>
{
    [Fact]
    public async Task Health_endpoint_reports_a_reachable_database_without_signing_in()
    {
        using var client = App.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

        using var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}
