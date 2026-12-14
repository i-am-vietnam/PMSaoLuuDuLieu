namespace SmartBackupMove.Core.Models;

public enum OperationState
{
    Planned, CopyIntent, Copying, StagingVerified, FileCommitted, ExistingVerified,
    MappingCommitted, BackupVerified, CleanupEligible, CleanupIntent, SourceQuarantined,
    NeedsRescan, Conflict, Failed, Cancelled, NeedsRecovery, UndoIntent, SourceRestored
}
