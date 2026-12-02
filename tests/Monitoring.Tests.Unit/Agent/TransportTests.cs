using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Monitoring.Agent.Outbox;
using Monitoring.Agent.Pipeline;
using Monitoring.Agent.Transport;
using Monitoring.Shared.Protocol;

namespace Monitoring.Tests.Unit.Agent;

/// <summary>Backoff and the response handling of the outbox sender (task 2.5).</summary>
public class TransportTests
{
    [Fact]
    public void Backoff_DoublesUpToTheCap_WithJitterInTheUpperHalf()
    {
        var backoff = new BackoffPolicy(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60), new Random(7));
        double[] caps = [1, 2, 4, 8, 16, 32, 60, 60, 60];

        foreach (var cap in caps)
        {
            Assert.InRange(backoff.NextDelay().TotalSeconds, cap / 2, cap);
        }

        backoff.Reset();
        Assert.InRange(backoff.NextDelay().TotalSeconds, 0.5, 1);
    }

    private sealed class ScriptedHandler(params HttpStatusCode?[] script) : HttpMessageHandler
    {
        private int _next;

        public List<string?> Tokens { get; } = [];

        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Tokens.Add(request.Headers.Authorization?.Parameter);
            Paths.Add(request.RequestUri!.AbsolutePath);
            var status = _next < script.Length ? script[_next++] : HttpStatusCode.Accepted;
            return status is { } code
                ? Task.FromResult(new HttpResponseMessage(code))
                : throw new HttpRequestException("connection refused");
        }
    }

    private static (OutboxSender Sender, ScriptedHandler Handler, InMemoryOutbox Outbox) Create(
        Func<string?> loadToken, params HttpStatusCode?[] script)
    {
        var handler = new ScriptedHandler(script);
        var http = new HttpClient(handler) { BaseAddress = new Uri("http://backend.test") };
        var outbox = new InMemoryOutbox(10);
        var sender = new OutboxSender(
            outbox,
            new BatchSender(http, "old-token"),
            new BackoffPolicy(TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(4), new Random(1)),
            loadToken,
            TimeSpan.FromMilliseconds(5),
            TimeProvider.System,
            NullLogger.Instance);
        return (sender, handler, outbox);
    }

    private static byte[] Body() => BatchAssembler.SealEmpty(AlgorithmId.Swing, Guid.NewGuid(), Guid.CreateVersion7());

    private static async Task RunUntilAsync(OutboxSender sender, Func<bool> done)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var loop = sender.RunAsync(stop.Token);
        while (!done() && !stop.IsCancellationRequested)
        {
            await Task.Delay(5);
        }

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop);
        Assert.True(done(), "The sender did not reach the expected state in time.");
    }

    [Fact]
    public async Task Accepted_RemovesTheBatch_OldestFirst()
    {
        var (sender, handler, outbox) = Create(() => null, HttpStatusCode.Accepted, HttpStatusCode.OK);
        outbox.Enqueue(Body());
        outbox.Enqueue(Body());

        await RunUntilAsync(sender, () => outbox.Count == 0);

        Assert.Equal(2, handler.Tokens.Count);
    }

    [Fact]
    public async Task EachBatch_GoesToTheEndpointOfItsAlgorithm()
    {
        var (sender, handler, outbox) = Create(() => null);
        outbox.Enqueue(Body());
        outbox.Enqueue(BatchAssembler.SealEmpty(AlgorithmId.Raw, Guid.NewGuid(), Guid.CreateVersion7()));
        outbox.Enqueue(BatchAssembler.SealEmpty(AlgorithmId.Gorilla, Guid.NewGuid(), Guid.CreateVersion7()));

        await RunUntilAsync(sender, () => outbox.Count == 0);

        Assert.Equal([BatchSender.OptimizedPath, BatchSender.RawPath, BatchSender.OptimizedPath], handler.Paths);
    }

    [Fact]
    public async Task BadRequest_DeadLettersTheBatch_AndMovesOn()
    {
        var (sender, handler, outbox) = Create(() => null, HttpStatusCode.BadRequest, HttpStatusCode.Accepted);
        outbox.Enqueue(Body());
        outbox.Enqueue(Body());

        await RunUntilAsync(sender, () => outbox.Count == 0);

        Assert.Equal(1, outbox.DeadLettered);
        Assert.Equal(2, handler.Tokens.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(null)]
    public async Task RetryableFailure_RetriesTheSameBatch_UntilAccepted(HttpStatusCode? failure)
    {
        var (sender, handler, outbox) = Create(() => null, failure, failure, HttpStatusCode.Accepted);
        outbox.Enqueue(Body());

        await RunUntilAsync(sender, () => outbox.Count == 0);

        Assert.Equal(3, handler.Tokens.Count);
        Assert.Equal(0, outbox.DeadLettered);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Unauthorized_KeepsTheOutbox_AndResumesWithTheNewToken(HttpStatusCode status)
    {
        string? stored = "old-token";
        var (sender, handler, outbox) = Create(() => stored, status);
        outbox.Enqueue(Body());
        outbox.Enqueue(Body());

        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var loop = sender.RunAsync(stop.Token);
        await Task.Delay(200);

        // Paused: one rejected request, nothing removed, no retry with the rejected token.
        Assert.Single(handler.Tokens);
        Assert.Equal(2, outbox.Count);

        stored = "new-token";
        while (outbox.Count > 0 && !stop.IsCancellationRequested)
        {
            await Task.Delay(5);
        }

        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop);
        Assert.Equal(["old-token", "new-token", "new-token"], handler.Tokens);
    }
}
