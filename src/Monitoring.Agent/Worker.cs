using Microsoft.Extensions.Options;
using Monitoring.Agent.Collectors;
using Monitoring.Agent.Credentials;
using Monitoring.Agent.Outbox;
using Monitoring.Agent.Pipeline;
using Monitoring.Agent.Transport;

namespace Monitoring.Agent;

/// <summary>
/// <c>run</c> mode: a 1 s timer drives the pipeline, a flush timer seals batches, and a separate loop
/// sends the outbox. Timestamps are whole Unix seconds of the tick.
/// </summary>
public sealed class Worker(IOptions<AgentOptions> options, TimeProvider clock, ILogger<Worker> logger) : BackgroundService
{
    private static readonly TimeSpan CredentialPollInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var stateDirectory = settings.ResolveStateDirectory();
        AgentDirectories.EnsurePrivate(stateDirectory);
        var store = CredentialStoreFactory.Create(stateDirectory);
        var credential = await WaitForCredentialAsync(store, stoppingToken);
        if (credential is null)
        {
            return;
        }

        var server = new Uri(settings.ServerUrl ?? credential.ServerUrl);
        if (server.Scheme != Uri.UriSchemeHttps && !server.IsLoopback)
        {
            logger.LogWarning("The server URL is not HTTPS. The agent token travels unencrypted; use TLS beyond a local demo.");
        }

        using var http = new HttpClient { BaseAddress = server, Timeout = RequestTimeout };
        using IOutbox outbox = settings.UsesSqliteOutbox
            ? new SqliteOutbox(Path.Combine(stateDirectory, "outbox.db"), settings.OutboxCapacity)
            : new InMemoryOutbox(settings.OutboxCapacity);
        var collectors = CollectorFactory.CreateForCurrentOs(logger);
        var traceDirectory = settings.ResolveTraceDirectory();
        using var trace = traceDirectory is null ? null : TraceRecorder.Create(traceDirectory, clock.GetUtcNow().ToUnixTimeSeconds());
        using var pipeline = new AgentPipeline(
            credential.HostId, settings.Algorithm, settings.Epsilon.For, collectors, outbox, trace, logger);
        var sender = new OutboxSender(
            outbox,
            new BatchSender(http, credential.Token),
            BackoffPolicy.Default(),
            () => store.Load()?.Token,
            CredentialPollInterval,
            clock,
            logger);

        // The transport has its own token, so the final batch can still leave after the stop signal.
        using var transportStop = new CancellationTokenSource();
        var transport = sender.RunAsync(transportStop.Token);
        logger.LogInformation(
            "Agent started: filter {Filter}, flush {Flush} s, outbox {Outbox} with {Queued} queued batches, trace {Trace}.",
            settings.Algorithm, settings.FlushSeconds, settings.UsesSqliteOutbox ? "sqlite" : "memory", outbox.Count,
            trace is null ? "off" : "on");

        long lastTick = 0;
        try
        {
            await RunTicksAsync(pipeline, sender, settings.FlushSeconds, tick => lastTick = tick, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        finally
        {
            if (lastTick > 0)
            {
                pipeline.Complete(lastTick);
                sender.Notify();
            }

            foreach (var collector in collectors)
            {
                collector.Dispose();
            }
        }

        await DrainAsync(outbox, transportStop);
        try
        {
            await transport;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task RunTicksAsync(
        AgentPipeline pipeline, OutboxSender sender, int flushSeconds, Action<long> onTick, CancellationToken stoppingToken)
    {
        // Start on a whole second, so rounding the tick time to the nearest second is stable.
        var now = clock.GetUtcNow();
        await Task.Delay(TimeSpan.FromMilliseconds(1000 - now.Millisecond), clock, stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        long lastTick = 0;
        long nextFlush = 0;
        do
        {
            var tick = (clock.GetUtcNow().ToUnixTimeMilliseconds() + 500) / 1000;
            if (tick <= lastTick)
            {
                continue;
            }

            // A skipped second reaches the pipeline as a missed tick or a gap, never as an invented sample.
            lastTick = tick;
            onTick(tick);
            pipeline.Tick(tick);
            if (nextFlush == 0)
            {
                nextFlush = NextFlush(tick, flushSeconds);
            }
            else if (tick >= nextFlush)
            {
                if (pipeline.Flush(tick))
                {
                    sender.Notify();
                }

                nextFlush = NextFlush(tick, flushSeconds);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    // Flush ticks fall on multiples of the flush interval.
    private static long NextFlush(long tick, int flushSeconds) => tick - tick % flushSeconds + flushSeconds;

    /// <summary>Gives the transport a few seconds to send what is queued, then stops it. A SQLite outbox keeps the rest.</summary>
    private async Task DrainAsync(IOutbox outbox, CancellationTokenSource transportStop)
    {
        var deadline = clock.GetUtcNow() + DrainTimeout;
        while (outbox.Count > 0 && clock.GetUtcNow() < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), clock);
        }

        await transportStop.CancelAsync();
    }

    private async Task<AgentCredential?> WaitForCredentialAsync(ICredentialStore store, CancellationToken stoppingToken)
    {
        var warned = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            if (store.Load() is { } credential)
            {
                return credential;
            }

            if (!warned)
            {
                logger.LogWarning("The agent is not enrolled. Run 'enroll --server <URL> --code <CODE>'. Waiting for a credential.");
                warned = true;
            }

            try
            {
                await Task.Delay(CredentialPollInterval, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
        }

        return null;
    }
}
