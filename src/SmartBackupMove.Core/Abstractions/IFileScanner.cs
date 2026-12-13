using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Abstractions;

public interface IFileScanner
{
    Task<ScanResult> ScanAsync(string root, CancellationToken cancellationToken, IProgress<JobProgress>? progress = null);
}
