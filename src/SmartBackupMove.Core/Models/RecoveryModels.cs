using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public enum RecoveryKind { IncompleteJob, InterruptedOperation, MissingLocation, Cleanup, StoreNeedsReconciliation }
public enum RecoveryAction { AdoptFinal, ResumeStaging, DiscardStaging, MarkOrphaned, FinalizePartialManifest, InvalidateLocation, AcknowledgeJob, UndoQuarantine, UndoQuarantineToAlternative, AcknowledgeUndo, AcknowledgeSourceKept }
public sealed record RecoveryItem(Guid JobId,Guid? OperationId,Guid? LocationId,RecoveryKind Kind,OperationState State,
    string Description,bool StagingExists,bool FinalExists,bool StagingVerified,bool FinalVerified,ImmutableArray<RecoveryAction> Actions)
{public bool SourceMatches {get;init;} public bool QuarantineMatches {get;init;} public bool BlocksNewJobs {get;init;}=true;}
public sealed record RecoveryReport(ImmutableArray<RecoveryItem> Items,bool RequiresReconciliation,bool VolumeMatches,string? Error)
{public FileIdentity? DestinationIdentity {get;init;} public bool BlocksBackup => RequiresReconciliation || !VolumeMatches || Error is not null || Items.Any(i=>i.BlocksNewJobs);}
public sealed record RecoveryActionResult(bool Succeeded,string? Error,string? ManifestPath=null);
