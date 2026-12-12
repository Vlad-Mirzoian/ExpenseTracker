using ExpenseTracker.Tests.Infrastructure;
using ExpenseTracker.Web.Services.Monobank;
using Microsoft.EntityFrameworkCore;

namespace ExpenseTracker.Tests;

public sealed class MonobankWorkerTests(WorkerAppFixture fixture) : AppTestBase(fixture), IClassFixture<WorkerAppFixture>
{
    [Fact]
    public async Task The_background_worker_syncs_on_its_own()
    {
        var user = await SignUpAsync();
        user.Bank.Card.AddOperation(App.Time.GetUtcNow() - TimeSpan.FromHours(1), -10_00, description: "Фонова");

        // The worker ticks on the fake clock; give it real time to finish each round.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (!await App.WithDbAsync(db => db.Transactions.AnyAsync(t => t.UserId == user.Id && t.Description == "Фонова")))
        {
            Assert.True(DateTime.UtcNow < deadline, "The worker did not import the operation.");
            App.Time.Advance(MonobankSchedule.TickInterval);
            await Task.Delay(100);
        }
    }
}
