using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Monitoring.Tests.Unit.Backend;

/// <summary>One TimescaleDB container and one backend instance shared by all backend tests (decision A15).</summary>
public sealed class BackendFixture : IAsyncLifetime
{
    // Keep in sync with docker-compose.yml.
    private const string Image = "timescale/timescaledb:2.22.1-pg17";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();
    private BackendFactory? _factory;
    private NpgsqlDataSource? _dataSource;

    public HttpClient Client { get; private set; } = null!;

    public NpgsqlDataSource DataSource => _dataSource!;

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        var connectionString = _container.GetConnectionString();
        _dataSource = NpgsqlDataSource.Create(connectionString);
        _factory = new BackendFactory(connectionString);
        Client = _factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        Client.Dispose();
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
        }

        await _container.DisposeAsync();
    }

    public async Task<Guid> CreateHostAsync(string status = "Active")
    {
        var id = Guid.NewGuid();
        await using var command = DataSource.CreateCommand(
            "INSERT INTO app.host (id, display_name, status, created_at) VALUES (@id, @name, @status, now())");
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("name", $"test-{id:N}");
        command.Parameters.AddWithValue("status", status);
        await command.ExecuteNonQueryAsync();
        return id;
    }

    public async Task<T?> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = DataSource.CreateCommand(sql);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? default : (T)result;
    }

    private sealed class BackendFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Development enables the dev host seeding that the open phase 1 endpoints rely on.
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Default", connectionString);
        }
    }
}

[CollectionDefinition(Name)]
public sealed class BackendCollection : ICollectionFixture<BackendFixture>
{
    public const string Name = "backend";
}
