using System.Buffers;
using MemoryPack;
using Microsoft.Extensions.Logging;

namespace Flow.Launcher.Core.Storage;

/// <summary>
/// Serialize and deserialize an object to and from a binary file.
/// </summary>
/// <remarks>
/// The object must be MemoryPackSerializable (see <see href="https://github.com/Cysharp/MemoryPack"/>).
/// </remarks>
public class BinaryStorage<T>(ILoggerFactory loggerFactory, string filePath)
    : Storage<T>(loggerFactory, filePath, false) where T : class, new()
{
    protected override T? Deserialize(Stream stream)
    {
        int length = checked((int)(stream.Length - stream.Position));
        byte[] buffer = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            stream.ReadExactly(buffer, 0, length);
            return MemoryPackSerializer.Deserialize<T>(buffer.AsSpan(0, length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    protected override Task<T?> DeserializeAsync(Stream stream)
        => MemoryPackSerializer.DeserializeAsync<T>(stream).AsTask();

    protected override void Serialize(Stream stream, T data)
    {
        using PooledBufferWriter writer = new();
        MemoryPackSerializer.Serialize(writer, data);
        stream.Write(writer.WrittenSpan);
    }

    private sealed class PooledBufferWriter : IBufferWriter<byte>, IDisposable
    {
        private byte[] _buffer = ArrayPool<byte>.Shared.Rent(4096);
        private int _index;

        public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _index);

        public void Advance(int count) => _index += count;

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return _buffer.AsMemory(_index);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return _buffer.AsSpan(_index);
        }

        private void EnsureCapacity(int sizeHint)
        {
            if (sizeHint <= 0)
                sizeHint = 256;

            if (_buffer.Length - _index >= sizeHint)
                return;

            int newSize = Math.Max(_buffer.Length * 2, _index + sizeHint);
            byte[] newBuffer = ArrayPool<byte>.Shared.Rent(newSize);
            _buffer.AsSpan(0, _index).CopyTo(newBuffer);
            ArrayPool<byte>.Shared.Return(_buffer);
            _buffer = newBuffer;
        }

        public void Dispose()
        {
            if (_buffer.Length > 0)
            {
                ArrayPool<byte>.Shared.Return(_buffer);
                _buffer = [];
            }
        }
    }
}
