using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Shared.Filters;

/// <summary>
/// Deadband filter: a sample becomes a knot when it differs from the last emitted value by more than
/// epsilon. The reconstruction is step-hold, never interpolation.
/// </summary>
public sealed class DeadbandFilter : ILossyFilter
{
    private readonly double _epsilon;
    private double _lastValue;
    private long _lastKnotTime;
    private long _lastTime;
    private bool _hasKnot;

    public DeadbandFilter(float epsilon)
    {
        if (!float.IsFinite(epsilon) || epsilon < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(epsilon), "Epsilon must be finite and not negative.");
        }

        Epsilon = epsilon;
        _epsilon = epsilon;
    }

    public AlgorithmId Algorithm => AlgorithmId.Deadband;

    public float Epsilon { get; }

    public bool TryAdd(in MetricPoint sample, out MetricPoint knot)
    {
        if (_hasKnot && sample.Timestamp <= _lastTime)
        {
            throw new ArgumentException("Samples must be added in strictly increasing time order.", nameof(sample));
        }

        _lastTime = sample.Timestamp;
        if (_hasKnot && Math.Abs(sample.Value - _lastValue) <= _epsilon)
        {
            knot = default;
            return false;
        }

        _lastValue = sample.Value;
        _lastKnotTime = sample.Timestamp;
        _hasKnot = true;
        knot = sample;
        return true;
    }

    /// <summary>Repeats the held value at the latest sample, which is exact under step-hold.</summary>
    public bool TryFlush(out MetricPoint knot)
    {
        if (!_hasKnot || _lastTime == _lastKnotTime)
        {
            knot = default;
            return false;
        }

        _lastKnotTime = _lastTime;
        knot = new MetricPoint(_lastTime, _lastValue);
        return true;
    }

    public void Reset() => _hasKnot = false;
}
