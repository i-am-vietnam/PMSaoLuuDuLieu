using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Abstractions;

public interface IContentHasher
{
    Task<ContentKey> ComputeAsync(Stream stream, CancellationToken cancellationToken);
}
