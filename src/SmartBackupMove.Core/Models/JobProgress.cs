namespace SmartBackupMove.Core.Models;

public sealed record JobProgress(string Phase, long FilesCompleted, long? FilesTotal,
    long BytesRead, long BytesCopied, string? CurrentRelativePath);
