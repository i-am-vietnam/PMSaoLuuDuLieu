using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public sealed record CatalogRoot(Guid RootId, string DisplayPath, FileIdentity Identity, string FileSystem, string Capabilities);
public sealed record CatalogJob(Guid JobId, Guid PlanId, string PlanDigest, Guid SourceRootId, Guid DestinationRootId,
    BackupMode Mode, OperationState Status, bool ScanComplete, DateTimeOffset CreatedUtc)
{
    public bool ManifestDurable { get; init; }
    public long CatalogSequence {get;init;}
    public bool RecoveryResolved {get;init;}
    public Guid? PartialManifestId {get;init;}
}
public enum LocationState { Committed, Invalid }
public sealed record ContentLocation(Guid LocationId, Guid DestinationRootId, ContentKey ContentKey,
    string DestinationRelativePath, FileIdentity Identity, DateTimeOffset VerifiedUtc, LocationState State)
{public bool RecoveryAcknowledged {get;init;}}
public sealed record SourceMapping(Guid MappingId, Guid JobId, Guid SourceRootId, string SourceRelativePath,
    string SourceFileId, ContentKey ContentKey, Guid LocationId, string OriginalMetadata, Guid? PreviousMappingId);
public sealed record JournalOperation(Guid OperationId, Guid JobId, string SourceRelativePath, ActionKind Action,
    OperationState State, string? StagingRelativePath, string? FinalRelativePath, FileIdentity ExpectedIdentity, string? ErrorCode)
{
    public ContentKey? ExpectedContentKey {get;init;}
    public string? OriginalMetadata {get;init;}
    public FileIdentity? StagingIdentity {get;init;}
    public Guid? PreviousMappingId {get;init;}
    public string Resolution {get;init;}="Pending";
}
public sealed record CleanupOperation(Guid OperationId, Guid MappingId, string OriginalRelativePath, string QuarantinePath,
    FileIdentity SourceIdentity, OperationState State, DateTimeOffset ConfirmedUtc, DateTimeOffset? VerifiedUtc)
{public string? UndoRelativePath {get;init;} public string? ErrorCode {get;init;} public DateTimeOffset? UndoConfirmedUtc {get;init;}}
public sealed record CatalogSnapshot(ImmutableArray<CatalogRoot> Roots, ImmutableArray<CatalogJob> Jobs,
    ImmutableArray<ContentLocation> Locations, ImmutableArray<SourceMapping> Mappings,
    ImmutableArray<JournalOperation> Operations, ImmutableArray<CleanupOperation> CleanupOperations)
{
    public bool HasPendingRecovery => Jobs.Any(j=>!j.ManifestDurable&&!j.RecoveryResolved) ||
        Locations.Any(l=>l.State==LocationState.Invalid&&!l.RecoveryAcknowledged) || CleanupOperations.Any(c=>c.State is not (OperationState.SourceQuarantined or OperationState.SourceRestored));
}
