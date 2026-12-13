using System.Buffers;
using System.Security.Cryptography;
using SmartBackupMove.Core.Abstractions;
using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Infrastructure.FileSystem;

public sealed class Sha256ContentHasher : IContentHasher
{
    public async Task<ContentKey> ComputeAsync(Stream stream, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stream);
        cancellationToken.ThrowIfCancellationRequested();
        var buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long length = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await stream.ReadAsync(buffer.AsMemory(0, 1024 * 1024), cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (read == 0)
                    break;
                hash.AppendData(buffer, 0, read);
                length = checked(length + read);
            }
            return new(length, Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }
}
