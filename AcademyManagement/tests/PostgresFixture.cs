using Npgsql;
using Testcontainers.PostgreSql;

namespace Academy.Testing;

// A dedicated local PostgreSQL instance can also be used when Docker is unavailable.
internal sealed class PostgresFixture : IAsyncDisposable
{
    private PostgreSqlContainer? container;
    private readonly string? admin = Environment.GetEnvironmentVariable("ACADEMY_TEST_POSTGRES");
    private readonly string database = "academy_test_" + Guid.NewGuid().ToString("N");
    public string ConnectionString { get; private set; } = "";

    public async Task StartAsync()
    {
        if (string.IsNullOrEmpty(admin))
        {
            container = new PostgreSqlBuilder("postgres:16").Build();
            await container.StartAsync();
            ConnectionString = container.GetConnectionString();
            return;
        }

        await using var connection = new NpgsqlConnection(admin);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand($"CREATE DATABASE {database}", connection);
        await command.ExecuteNonQueryAsync();
        ConnectionString = new NpgsqlConnectionStringBuilder(admin) { Database = database, Pooling = false }.ConnectionString;
    }

    public async ValueTask DisposeAsync()
    {
        if (container != null) await container.DisposeAsync();
        else if (ConnectionString.Length > 0)
        {
            await using var connection = new NpgsqlConnection(admin);
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
