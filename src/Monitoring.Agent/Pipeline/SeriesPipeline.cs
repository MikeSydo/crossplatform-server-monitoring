using System.Buffers;
using Monitoring.Shared.Filters;
using Monitoring.Shared.Gorilla;
using Monitoring.Shared.Metrics;
using Monitoring.Shared.Protocol;

namespace Monitoring.Agent.Pipeline;

/// <summary>
/// Stages S1 to S3 of one metric series: lossy filter, anchor policy, and the Gorilla stream of the
/// current batch (TELEMETRY_PIPELINE.md sections 3 to 5). Nothing is shared with other series.
/// </summary>
public sealed class SeriesPipeline : IDisposable
{
    // Enough for a 30 s flush at one knot per second, so the buffer normally never grows.
    private const int InitialBufferBytes = 1024;

    private readonly ILossyFilter _filter;
    private byte[] _buffer;
    private GorillaEncoderState _encoder;
    private long _lastSampleTime;
    private long _lastKnotTime;
    private bool _hasSample;
    private bool _runActive;
    private int _rawCount;
    private int _knotCount;
    private int _anchorCount;

    public SeriesPipeline(MetricKind kind, ILossyFilter filter)
    {
        Kind = kind;
        _filter = filter;
        _buffer = ArrayPool<byte>.Shared.Rent(InitialBufferBytes);
        Array.Clear(_buffer);
    }

    public MetricKind Kind { get; }

    /// <summary>True when the current stream holds at least one knot. A series without knots is left out of the batch.</summary>
    public bool HasKnots => _knotCount > 0;

    public ReadOnlySpan<byte> Stream => _buffer.AsSpan(0, _encoder.ByteLength);

    /// <summary>Section header of the current stream. The raw count covers every sample since the last sealed stream.</summary>
    public SeriesSection Section => new(
        Kind,
        _filter.Epsilon,
        checked((ushort)_rawCount),
        checked((ushort)_knotCount),
        checked((ushort)_anchorCount),
        checked((ushort)_encoder.ByteLength));

    public void Add(in MetricPoint sample)
    {
        // A value the backend would reject, or a clock that did not advance, yields no sample.
        if (!double.IsFinite(sample.Value) || (_hasSample && sample.Timestamp <= _lastSampleTime))
        {
            return;
        }

        _rawCount++;
        if (_hasSample && AnchorPolicy.IsGap(_lastSampleTime, sample.Timestamp))
        {
            if (_filter.TryFlush(out var closing))
            {
                Emit(closing);
            }

            _filter.Reset();
            _runActive = false;
        }
        else if (_runActive && AnchorPolicy.IsOverdue(_lastKnotTime, sample.Timestamp) && _filter.TryFlush(out var early))
        {
            // Samples 2 s apart can step over T_max, so anchor at the previous sample first.
            Emit(early, isAnchor: true);
        }

        if (_filter.TryAdd(sample, out var knot))
        {
            Emit(knot);
            if (!_runActive)
            {
                // Run-start marker: the first knot of a run is written twice, so the backend does not join it to the previous knot.
                Emit(knot);
                _runActive = true;
            }
        }
        else if (_runActive && AnchorPolicy.IsDue(_lastKnotTime, sample.Timestamp) && _filter.TryFlush(out var anchor))
        {
            Emit(anchor, isAnchor: true);
        }

        _lastSampleTime = sample.Timestamp;
        _hasSample = true;
    }

    /// <summary>Closes the open segment at the latest sample, for the end of a feed or a shutdown.</summary>
    public void Complete()
    {
        if (_filter.TryFlush(out var knot))
        {
            Emit(knot);
        }
    }

    /// <summary>Starts an empty stream after the current one was copied into a batch. The filter keeps its open segment.</summary>
    public void ResetStream()
    {
        Array.Clear(_buffer, 0, _encoder.ByteLength);
        _encoder = default;
        _rawCount = 0;
        _knotCount = 0;
        _anchorCount = 0;
    }

    public void Dispose()
    {
        if (_buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = [];
        }
    }

    private void Emit(in MetricPoint knot, bool isAnchor = false)
    {
        var status = GorillaEncoder.TryAppend(ref _encoder, _buffer, knot);
        if (status == GorillaEncodeStatus.BufferFull)
        {
            Grow();
            status = GorillaEncoder.TryAppend(ref _encoder, _buffer, knot);
        }

        if (status != GorillaEncodeStatus.Ok)
        {
            throw new InvalidOperationException($"The knot cannot be encoded: {status}.");
        }

        _knotCount++;
        if (isAnchor)
        {
            _anchorCount++;
        }

        _lastKnotTime = knot.Timestamp;
    }

    private void Grow()
    {
        var larger = ArrayPool<byte>.Shared.Rent(_buffer.Length * 2);
        Array.Clear(larger);
        _buffer.AsSpan(0, _encoder.ByteLength).CopyTo(larger);
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = larger;
    }
}
