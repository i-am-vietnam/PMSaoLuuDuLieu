using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Abstractions;

public interface IPathGuard
{
    Task<PathGuardResult> ValidateAsync(string sourceRoot, string destinationRoot, CancellationToken cancellationToken);
}
