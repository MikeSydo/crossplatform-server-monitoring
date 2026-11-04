namespace Monitoring.Agent.Transport;

/// <summary>
/// Exponential backoff from <paramref name="initial"/> to <paramref name="max"/> with jitter: each delay is
/// drawn from the upper half of the current step, so agents that failed together do not retry together.
/// </summary>
public sealed class BackoffPolicy(TimeSpan initial, TimeSpan max, Random random)
{
    private int _attempt;

    public static BackoffPolicy Default() => new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60), Random.Shared);

    public TimeSpan NextDelay()
    {
        // 2^attempt overflows nothing below the cap, because the exponent stops growing once the cap is reached.
        var step = initial.TotalMilliseconds * Math.Pow(2, _attempt);
        if (step < max.TotalMilliseconds)
        {
            _attempt++;
        }

        var capped = Math.Min(step, max.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(capped * (0.5 + random.NextDouble() * 0.5));
    }

    public void Reset() => _attempt = 0;
}
