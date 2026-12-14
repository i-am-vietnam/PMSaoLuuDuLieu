using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

public class CleanupPolicyTests
{
    private static CleanupContext Complete => new()
    {
        MoveFeatureVerified=true,ManifestIsFull=true,SourceHasSingleLink=true,SourceHasNoAlternateStreams=true,SourceNotEncrypted=true,SourceNotCloudOrReparse=true,
        MappingId = TestData.PlanId, Mode = BackupMode.Move,
        ScanComplete = true, CurrentPlanApproved = true, ManifestDurable = true, RecoveryReconciled = true,
        FileListConfirmed = true, MappingCommitted = true, MappingHasTargetAndContentKey = true,
        DestinationExistsAndReadable = true, DestinationWithinExpectedRootAndVolume = true,
        SourceIdentityAndContentMatch = true, DistinctFileIdentities = true, DifferentVolumes = true,
        TestedNtfsVolumes = true, SourceMetadataSupported = true, StableHandlesHeld = true,
        FreshBytesAndHashMatch = true, QuarantineIdentityValid = true, QuarantineOnSourceVolume = true,
        QuarantineOutsideDestination = true, QuarantineTargetAvailable = true, JournalIntentDurable = true,
        CancellationNotRequested = true
    };

    [Fact]
    public void DefaultCleanup_IsBlocked()
    {
        var result = CleanupPolicy.Evaluate(new());
        Assert.False(result.Eligible);
        Assert.NotEmpty(result.Reasons);
        Assert.True(result.RequiresFreshVerification);
    }

    public static IEnumerable<object[]> MissingConditions()
    {
        var c = Complete;
        yield return [c with { MoveFeatureVerified=false }];
        yield return [c with { ManifestIsFull=false }];
        yield return [c with { SourceHasSingleLink=false }];
        yield return [c with { SourceHasNoAlternateStreams=false }];
        yield return [c with { SourceNotEncrypted=false }];
        yield return [c with { SourceNotCloudOrReparse=false }];
        yield return [c with { Mode = BackupMode.Backup }];
        yield return [c with { MappingId = Guid.Empty }];
        yield return [c with { ScanComplete = false }];
        yield return [c with { CurrentPlanApproved = false }];
        yield return [c with { ManifestDurable = false }];
        yield return [c with { RecoveryReconciled = false }];
        yield return [c with { FileListConfirmed = false }];
        yield return [c with { MappingCommitted = false }];
        yield return [c with { MappingHasTargetAndContentKey = false }];
        yield return [c with { DestinationExistsAndReadable = false }];
        yield return [c with { DestinationWithinExpectedRootAndVolume = false }];
        yield return [c with { SourceIdentityAndContentMatch = false }];
        yield return [c with { DistinctFileIdentities = false }];
        yield return [c with { DifferentVolumes = false }];
        yield return [c with { TestedNtfsVolumes = false }];
        yield return [c with { SourceMetadataSupported = false }];
        yield return [c with { StableHandlesHeld = false }];
        yield return [c with { FreshBytesAndHashMatch = false }];
        yield return [c with { QuarantineIdentityValid = false }];
        yield return [c with { QuarantineOnSourceVolume = false }];
        yield return [c with { QuarantineOutsideDestination = false }];
        yield return [c with { QuarantineTargetAvailable = false }];
        yield return [c with { JournalIntentDurable = false }];
        yield return [c with { CancellationNotRequested = false }];
    }

    [Theory]
    [MemberData(nameof(MissingConditions))]
    public void MissingAnyCondition_BlocksCleanup(CleanupContext context)
    {
        var result = CleanupPolicy.Evaluate(context);
        Assert.False(result.Eligible);
        Assert.NotEmpty(result.Reasons);
        Assert.True(result.RequiresFreshVerification);
    }

    [Fact]
    public void CompleteContext_IsOnlyAnAssessment()
    {
        var result = CleanupPolicy.Evaluate(Complete);
        Assert.True(result.Eligible);
        Assert.Equal(TestData.PlanId, result.MappingId);
        Assert.Empty(result.Reasons);
        Assert.True(result.RequiresFreshVerification);
    }
}
