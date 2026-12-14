namespace SmartBackupMove.Core.Models;

// Chỉ là dữ kiện đánh giá. Không phải token và không được dùng làm quyền Move.
public sealed record CleanupContext
{
    public bool MoveFeatureVerified {get;init;}
    public bool ManifestIsFull {get;init;}
    public bool SourceHasSingleLink {get;init;}
    public bool SourceHasNoAlternateStreams {get;init;}
    public bool SourceNotEncrypted {get;init;}
    public bool SourceNotCloudOrReparse {get;init;}
    public Guid MappingId { get; init; }
    public BackupMode Mode { get; init; } = BackupMode.Backup;
    public bool ScanComplete { get; init; }
    public bool CurrentPlanApproved { get; init; }
    public bool ManifestDurable { get; init; }
    public bool RecoveryReconciled { get; init; }
    public bool FileListConfirmed { get; init; }
    public bool MappingCommitted { get; init; }
    public bool MappingHasTargetAndContentKey { get; init; }
    public bool DestinationExistsAndReadable { get; init; }
    public bool DestinationWithinExpectedRootAndVolume { get; init; }
    public bool SourceIdentityAndContentMatch { get; init; }
    public bool DistinctFileIdentities { get; init; }
    public bool DifferentVolumes { get; init; }
    public bool TestedNtfsVolumes { get; init; }
    public bool SourceMetadataSupported { get; init; }
    public bool StableHandlesHeld { get; init; }
    public bool FreshBytesAndHashMatch { get; init; }
    public bool QuarantineIdentityValid { get; init; }
    public bool QuarantineOnSourceVolume { get; init; }
    public bool QuarantineOutsideDestination { get; init; }
    public bool QuarantineTargetAvailable { get; init; }
    public bool JournalIntentDurable { get; init; }
    public bool CancellationNotRequested { get; init; }
}
