using System.Collections.Concurrent;
using ExpenseTracker.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ExpenseTracker.Tests.Infrastructure.PostgresServer))]

namespace ExpenseTracker.Tests.Infrastructure;

/// <summary>
/// One PostgreSQL server for the whole test run; every test class gets its own database.
/// Set ET_TEST_POSTGRES to a connection string (a user that may create databases) to use an
/// existing server; otherwise a postgres:18 container is started with Testcontainers (needs Docker).
/// </summary>
public sealed class PostgresServer : IAsyncLifetime
{
    public const string ExternalServerVariable = "ET_TEST_POSTGRES";

    private readonly ConcurrentBag<string> databases = [];
    private PostgreSqlContainer? container;
    private string serverConnectionString = string.Empty;

    public async ValueTask InitializeAsync()
    {
        var external = Environment.GetEnvironmentVariable(ExternalServerVariable);
        if (!string.IsNullOrWhiteSpace(external))
        {
            serverConnectionString = external;
            return;
        }

        container = new PostgreSqlBuilder("postgres:18-alpine").Build();
        await container.StartAsync();
        serverConnectionString = container.GetConnectionString();
    }

    /// <summary>Creates an empty database, applies the migrations and returns its connection string.</summary>
    public async Task<string> CreateDatabaseAsync()
    {
        var name = "et_test_" + Guid.NewGuid().ToString("N");
        await using (var connection = new NpgsqlConnection(serverConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await command.ExecuteNonQueryAsync();
        }
        databases.Add(name);

        var connectionString = new NpgsqlConnectionStringBuilder(serverConnectionString) { Database = name }.ConnectionString;
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options;
        await using (var db = new AppDbContext(options))
        {
            await db.Database.MigrateAsync();
        }
        return connectionString;
    }

    public async ValueTask DisposeAsync()
    {
        if (container is not null)
        {
            await container.DisposeAsync();
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await using var connection = new NpgsqlConnection(serverConnectionString);
        await connection.OpenAsync();
        foreach (var name in databases)
        {
            await using var command = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
