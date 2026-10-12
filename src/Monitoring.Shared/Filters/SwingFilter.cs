using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Shared.Filters;

/// <summary>
/// Swing filter with connected segments. A segment starts at the last knot and keeps the interval of
/// slopes whose line passes within epsilon of every sample since then. Knots lie on the fitted line,
/// so the reconstruction is linear interpolation between them.
/// </summary>
public sealed class SwingFilter : ILossyFilter
{
    private readonly double _epsilon;
    private MetricPoint _start;
    private double _lowerSlope;
    private double _upperSlope;
    private long _lastTime;
    private bool _hasStart;
    private bool _hasInterval;

    public SwingFilter(float epsilon)
    {
        if (!float.IsFinite(epsilon) || epsilon < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(epsilon), "Epsilon must be finite and not negative.");
        }

        Epsilon = epsilon;
        _epsilon = epsilon;
    }

    public AlgorithmId Algorithm => AlgorithmId.Swing;

    public float Epsilon { get; }

    public bool TryAdd(in MetricPoint sample, out MetricPoint knot)
    {
        if (!_hasStart)
        {
            _start = sample;
            _lastTime = sample.Timestamp;
            _hasStart = true;
            _hasInterval = false;
            knot = sample;
            return true;
        }

        if (sample.Timestamp <= _lastTime)
        {
            throw new ArgumentException("Samples must be added in strictly increasing time order.", nameof(sample));
        }

        knot = default;
        var closed = false;
        SlopesTo(sample, out var lower, out var upper);
        if (_hasInterval && (lower > _upperSlope || upper < _lowerSlope))
        {
            // No single line fits the new sample too: close at the previous sample and start over from that knot.
            knot = Close();
            closed = true;
            SlopesTo(sample, out lower, out upper);
        }

        if (_hasInterval)
        {
            _lowerSlope = Math.Max(_lowerSlope, lower);
            _upperSlope = Math.Min(_upperSlope, upper);
        }
        else
        {
            _lowerSlope = lower;
            _upperSlope = upper;
            _hasInterval = true;
        }

        _lastTime = sample.Timestamp;
        return closed;
    }

    public bool TryFlush(out MetricPoint knot)
    {
        if (!_hasInterval)
        {
            knot = default;
            return false;
        }

        knot = Close();
        return true;
    }

    public void Reset()
    {
        _hasStart = false;
        _hasInterval = false;
    }

    // Slopes of the lines from the segment start through the bottom and the top of the sample's epsilon band.
    private void SlopesTo(in MetricPoint sample, out double lower, out double upper)
    {
        double elapsed = sample.Timestamp - _start.Timestamp;

        // Taking the rise first keeps the two slopes symmetric, so a flat signal closes on exactly the same value.
        var rise = sample.Value - _start.Value;
        lower = (rise - _epsilon) / elapsed;
        upper = (rise + _epsilon) / elapsed;
    }

    // Any slope inside the interval keeps the bound. The middle one keeps the knot away from both limits.
    private MetricPoint Close()
    {
        var slope = _lowerSlope + (_upperSlope - _lowerSlope) / 2;
        var knot = new MetricPoint(_lastTime, _start.Value + slope * (_lastTime - _start.Timestamp));
        _start = knot;
        _hasInterval = false;
        return knot;
    }
}
