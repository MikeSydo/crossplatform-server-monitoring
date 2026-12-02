using System.Collections.Concurrent;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Monitoring.Backend.Auth;
using Monitoring.Shared.Protocol;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Monitoring.Tests.Unit.Backend;

/// <summary>One TimescaleDB container and one backend instance shared by all backend tests (decision A15).</summary>
public sealed class BackendFixture : IAsyncLifetime
{
    // Keep in sync with docker-compose.yml.
    private const string Image = "timescale/timescaledb:2.22.1-pg17";

    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();
    private readonly ConcurrentDictionary<Guid, string> _tokens = new();
    private BackendFactory? _factory;
    private NpgsqlDataSource? _dataSource;

    public HttpClient Client { get; private set; } = null!;

    public WebApplicationFactory<Program> Factory => _factory!;

    public NpgsqlDataSource DataSource => _dataSource!;

    public string ConnectionString => _container.GetConnectionString();

    /// <summary>Every log message the backend wrote, so tests can check that no secret was logged.</summary>
    public ConcurrentQueue<string> Logs { get; } = new();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        var connectionString = _container.GetConnectionString();
        _dataSource = NpgsqlDataSource.Create(connectionString);
        _factory = new BackendFactory(connectionString, Logs);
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

    /// <summary>Creates a host with an active agent credential. Its token is available through <see cref="TokenFor"/>.</summary>
    public async Task<Guid> CreateHostAsync(string status = "Active")
    {
        var id = Guid.NewGuid();
        await using (var command = DataSource.CreateCommand(
            "INSERT INTO app.host (id, display_name, status, created_at) VALUES (@id, @name, @status, now())"))
        {
            command.Parameters.AddWithValue("id", id);
            command.Parameters.AddWithValue("name", $"test-{id:N}");
            command.Parameters.AddWithValue("status", status);
            await command.ExecuteNonQueryAsync();
        }

        var credentialId = Guid.NewGuid();
        var token = TokenFormat.CreateToken(credentialId, out var secretHash);
        await using (var command = DataSource.CreateCommand(
            "INSERT INTO app.agent_credential (id, host_id, secret_hash, created_at) VALUES (@id, @host, @hash, now())"))
        {
            command.Parameters.AddWithValue("id", credentialId);
            command.Parameters.AddWithValue("host", id);
            command.Parameters.AddWithValue("hash", secretHash);
            await command.ExecuteNonQueryAsync();
        }

        _tokens[id] = token;
        return id;
    }

    public string TokenFor(Guid hostId) => _tokens[hostId];

    /// <summary>
    /// Posts a batch body with the token of <paramref name="asHost"/>, or else of the host named in its
    /// envelope, so ingest tests authenticate as that host. Without a known host the request has no token.
    /// </summary>
    public Task<HttpResponseMessage> PostBatchAsync(
        string path, byte[] body, string? contentType = "application/octet-stream", Guid? asHost = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(body) };
        if (contentType is not null)
        {
            request.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        }

        var hostId = asHost ?? (body.Length >= ProtocolConstants.HeaderSize ? new Guid(body.AsSpan(4, 16), bigEndian: true) : Guid.Empty);
        if (_tokens.TryGetValue(hostId, out var token))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return Client.SendAsync(request);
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

    private sealed class BackendFactory(string connectionString, ConcurrentQueue<string> logs) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Development maps the open host endpoints that the enrollment tests rely on (decision A9).
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Default", connectionString);

            // All test requests share one client address, so the enroll rate limit must not bite here.
            builder.UseSetting("Enrollment:RateLimitPerMinute", "100000");
            builder.ConfigureLogging(logging => logging
                .SetMinimumLevel(LogLevel.Debug)
                .AddProvider(new CapturingLoggerProvider(logs)));
        }
    }

    private sealed class CapturingLoggerProvider(ConcurrentQueue<string> logs) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(logs);

        public void Dispose()
        {
        }
    }

    private sealed class CapturingLogger(ConcurrentQueue<string> logs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            logs.Enqueue($"{formatter(state, exception)} {exception}");
    }
}

[CollectionDefinition(Name)]
public sealed class BackendCollection : ICollectionFixture<BackendFixture>
{
    public const string Name = "backend";
}
