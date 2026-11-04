using System.Buffers;
using Microsoft.Win32.SafeHandles;

namespace Monitoring.Agent.Collectors.Linux;

/// <summary>
/// A /proc file kept open for the agent's lifetime. Reading from offset 0 makes the kernel generate
/// fresh content, so each tick reuses the handle and a pooled buffer instead of opening the file again.
/// </summary>
internal sealed class ProcFile : IDisposable
{
    private readonly SafeFileHandle _handle;
    private byte[] _buffer;

    public ProcFile(string path, int initialBufferBytes)
    {
        _handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        _buffer = ArrayPool<byte>.Shared.Rent(initialBufferBytes);
    }

    /// <summary>Reads only the start of the file, for files whose first line is all that is needed.</summary>
    public ReadOnlySpan<byte> ReadStart() => _buffer.AsSpan(0, RandomAccess.Read(_handle, _buffer, 0));

    /// <summary>Reads the whole file. The buffer grows when the content fills it.</summary>
    public ReadOnlySpan<byte> ReadAll()
    {
        var total = 0;
        while (true)
        {
            if (total == _buffer.Length)
            {
                var larger = ArrayPool<byte>.Shared.Rent(_buffer.Length * 2);
                _buffer.AsSpan(0, total).CopyTo(larger);
                ArrayPool<byte>.Shared.Return(_buffer);
                _buffer = larger;
            }

            var read = RandomAccess.Read(_handle, _buffer.AsSpan(total), total);
            if (read == 0)
            {
                return _buffer.AsSpan(0, total);
            }

            total += read;
        }
    }

    public void Dispose()
    {
        _handle.Dispose();
        if (_buffer.Length > 0)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = [];
        }
    }
}
