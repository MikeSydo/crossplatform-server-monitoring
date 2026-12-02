using Microsoft.Extensions.Options;
using Monitoring.Agent;
using Monitoring.Agent.Cli;
using Monitoring.Agent.Mock;

const string usage = """
    Usage: Monitoring.Agent [run]                                  sample, filter, and send (default)
           Monitoring.Agent enroll --server URL --code CODE        redeem a one-time enrollment code
           Monitoring.Agent mock-feed [options]                    send a deterministic mock trace (development)
           Monitoring.Agent replay --trace FILE [options]          replay a trace offline through every filter (research)
    """;

switch (args)
{
    case ["mock-feed", .. var feedArgs]:
        return await MockFeedCommand.RunAsync(feedArgs);

    case ["replay", .. var replayArgs]:
        return await ReplayCommand.RunAsync(replayArgs);

    case ["enroll", .. var enrollArgs]:
    {
        // Same configuration sources as run, so a configured state directory applies to enrollment too.
        var settings = CreateBuilder([]).Configuration.GetSection(AgentOptions.Section).Get<AgentOptions>() ?? new AgentOptions();
        return await EnrollCommand.RunAsync(enrollArgs, settings);
    }

    case [] or ["run", ..]:
    {
        var builder = CreateBuilder(args is ["run", .. var runArgs] ? runArgs : args);

        // Both are no-ops unless the process runs under systemd or the Windows service manager.
        builder.Services.AddSystemd();
        builder.Services.AddWindowsService(service => service.ServiceName = "MonitoringAgent");

        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddOptions<AgentOptions>()
            .Bind(builder.Configuration.GetSection(AgentOptions.Section))
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<AgentOptions>, AgentOptionsValidator>();
        builder.Services.AddHostedService<Worker>();

        await builder.Build().RunAsync();
        return 0;
    }

    default:
        await Console.Error.WriteLineAsync(usage);
        return 2;
}

// The content root is the agent directory, so a service started from / still finds appsettings.json.
static HostApplicationBuilder CreateBuilder(string[] arguments) =>
    Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
    {
        Args = arguments,
        ContentRootPath = AppContext.BaseDirectory,
    });

/// <summary>Reports every configuration error at startup instead of only the first.</summary>
internal sealed class AgentOptionsValidator : IValidateOptions<AgentOptions>
{
    public ValidateOptionsResult Validate(string? name, AgentOptions options)
    {
        var errors = options.Validate().ToList();
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
