using System.Buffers;
using SmartBackupMove.Core.Abstractions;

namespace SmartBackupMove.Infrastructure.FileSystem;

public sealed class StreamingByteComparer : IByteComparer
{
    public async Task<bool> AreEqualAsync(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (source.CanSeek && destination.CanSeek && source.Length - source.Position != destination.Length - destination.Position)
            return false;
        const int size = 64 * 1024;
        var first = ArrayPool<byte>.Shared.Rent(size);
        var second = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var a = await source.ReadAtLeastAsync(first.AsMemory(0, size), size, false, cancellationToken).ConfigureAwait(false);
                var b = await destination.ReadAtLeastAsync(second.AsMemory(0, size), size, false, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (a != b || !first.AsSpan(0, a).SequenceEqual(second.AsSpan(0, b)))
                    return false;
                if (a == 0)
                    return true;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(first);
            ArrayPool<byte>.Shared.Return(second);
        }
    }
}
