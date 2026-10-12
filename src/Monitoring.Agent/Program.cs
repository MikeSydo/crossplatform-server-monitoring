using Monitoring.Agent;
using Monitoring.Agent.Mock;

if (args is ["mock-feed", .. var feedArgs])
{
    return await MockFeedCommand.RunAsync(feedArgs);
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
return 0;
