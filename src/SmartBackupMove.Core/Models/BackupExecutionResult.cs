using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public sealed record BackupFileResult(Guid ActionId, Guid OperationId, string SourceRelativePath,
    string? TargetRelativePath, OperationState State, bool CreatedNewFile, Guid? MappingId, string? Error);

public sealed record BackupExecutionResult(Guid JobId, ImmutableArray<BackupFileResult> Files,
    bool ManifestDurable, bool IsComplete, string? Error);
