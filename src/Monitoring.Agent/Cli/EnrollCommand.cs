using System.Reflection;
using System.Runtime.InteropServices;
using Monitoring.Agent.Credentials;
using Monitoring.Agent.Transport;
using Monitoring.Shared.Contracts;

namespace Monitoring.Agent.Cli;

/// <summary>
/// <c>enroll</c>: redeems a one-time code for the agent token and stores it with the server URL in the
/// state directory (ARCHITECTURE.md section 4.2). Neither the code nor the token is printed.
/// </summary>
public static class EnrollCommand
{
    private const string Usage = """
        Usage: enroll --server URL --code CODE [--state DIRECTORY]
        The state directory defaults to Agent:StateDirectory, then /var/lib/monitoring-agent on Linux
        and %ProgramData%\MonitoringAgent on Windows.
        """;

    public static async Task<int> RunAsync(string[] args, AgentOptions options, CancellationToken cancellationToken = default)
    {
        if (!TryParse(args, out var server, out var code, out var stateOverride))
        {
            await Console.Error.WriteLineAsync(Usage);
            return 2;
        }

        if (stateOverride is not null)
        {
            options.StateDirectory = stateOverride;
        }

        var stateDirectory = options.ResolveStateDirectory();
        using var http = new HttpClient { BaseAddress = server, Timeout = TimeSpan.FromSeconds(30) };
        var result = await EnrollmentClient.EnrollAsync(http, CreateRequest(code), cancellationToken);
        if (result.Response is not { } response)
        {
            await Console.Error.WriteLineAsync($"Enrollment failed: {result.Error}.");
            return 1;
        }

        CredentialStoreFactory.Create(stateDirectory).Save(new AgentCredential(response.HostId, response.Token, server.ToString()));
        Console.WriteLine($"Enrolled. The credential is stored in {stateDirectory}. Start the agent with 'run'.");
        return 0;
    }

    public static EnrollRequest CreateRequest(string code) => new(
        code,
        Environment.MachineName,
        OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : RuntimeInformation.OSDescription,
        RuntimeInformation.OSDescription,
        typeof(EnrollCommand).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    private static bool TryParse(string[] args, out Uri server, out string code, out string? state)
    {
        server = null!;
        code = "";
        state = null;
        if (args.Length % 2 != 0)
        {
            return false;
        }

        for (var i = 0; i < args.Length; i += 2)
        {
            var value = args[i + 1];
            switch (args[i])
            {
                case "--server" when Uri.TryCreate(value, UriKind.Absolute, out var uri):
                    server = uri;
                    break;
                case "--code" when !string.IsNullOrWhiteSpace(value):
                    code = value.Trim();
                    break;
                case "--state":
                    state = value;
                    break;
                default:
                    return false;
            }
        }

        return server is not null && code.Length > 0;
    }
}
