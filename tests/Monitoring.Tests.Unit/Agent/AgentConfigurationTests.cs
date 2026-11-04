using Monitoring.Agent;
using Monitoring.Agent.Cli;
using Monitoring.Agent.Credentials;
using Monitoring.Shared.Contracts;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Agent;

/// <summary>Agent options, credential stores, and secret redaction (tasks 2.1 and 2.9).</summary>
public sealed class AgentConfigurationTests : IDisposable
{
    private const string Token = "mst_0123456789abcdef0123456789abcdef.c2VjcmV0LXNlY3JldC1zZWNyZXQtc2VjcmV0LXNlY3JldA";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"agent-state-{Guid.NewGuid():N}");

    [Fact]
    public void DefaultOptions_AreValid()
    {
        var options = new AgentOptions();

        Assert.Empty(options.Validate());
        Assert.Equal(AlgorithmId.Swing, options.Algorithm);
        Assert.True(options.UsesSqliteOutbox);
        Assert.Equal(1000f, options.Epsilon.For(MetricKind.NetTx));
    }

    [Fact]
    public void InvalidOptions_ReportEveryError()
    {
        var options = new AgentOptions
        {
            ServerUrl = "not a url",
            FlushSeconds = 5,
            Filter = "median",
            Outbox = "redis",
            OutboxCapacity = 0,
            Epsilon = new EpsilonOptions { Cpu = -1, Net = float.NaN },
        };

        Assert.Equal(8, options.Validate().Count());
    }

    [Fact]
    public void RelativeStateDirectory_ResolvesAgainstTheAgentDirectory()
    {
        var options = new AgentOptions { StateDirectory = "agent-state" };

        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "agent-state"), options.ResolveStateDirectory());
    }

    [Fact]
    public void FileCredentialStore_RoundTrips_AndIsReadableOnlyByTheOwner()
    {
        var store = new FileCredentialStore(_directory);
        Assert.Null(store.Load());

        var credential = new AgentCredential(Guid.NewGuid(), Token, "http://localhost:5103/");
        store.Save(credential);

        Assert.Equal(credential, store.Load());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(_directory, "credential.json")));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(_directory));
        }
    }

    [Fact]
    public void PlatformCredentialStore_RoundTrips_AndDoesNotStoreTheTokenInPlainTextOnWindows()
    {
        var store = CredentialStoreFactory.Create(_directory);
        var credential = new AgentCredential(Guid.NewGuid(), Token, "https://monitoring.example/");

        store.Save(credential);

        Assert.Equal(credential, store.Load());
        if (OperatingSystem.IsWindows())
        {
            var bytes = File.ReadAllBytes(Path.Combine(_directory, "credential.dat"));
            Assert.DoesNotContain(Token, System.Text.Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Secrets_AreLeftOutOfToString()
    {
        Assert.DoesNotContain(Token, new AgentCredential(Guid.NewGuid(), Token, "http://x/").ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Token, new EnrollResponse(Guid.NewGuid(), Token).ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("code-123", EnrollCommand.CreateRequest("code-123").ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("code-123", new CreateHostResponse(Guid.NewGuid(), "code-123", DateTimeOffset.UtcNow).ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("code-123", new EnrollmentCodeResponse("code-123", DateTimeOffset.UtcNow).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void EnrollRequest_DescribesThisHost()
    {
        var request = EnrollCommand.CreateRequest("code");

        Assert.Equal(Environment.MachineName, request.Hostname);
        Assert.Equal(OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : request.OsFamily, request.OsFamily);
        Assert.False(string.IsNullOrEmpty(request.OsVersion));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }
}
