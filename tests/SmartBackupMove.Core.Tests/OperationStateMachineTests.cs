using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

public class OperationStateMachineTests
{
    [Theory]
    [InlineData(OperationState.Planned, OperationState.CopyIntent)]
    [InlineData(OperationState.CopyIntent, OperationState.Copying)]
    [InlineData(OperationState.Copying, OperationState.StagingVerified)]
    [InlineData(OperationState.StagingVerified, OperationState.FileCommitted)]
    [InlineData(OperationState.FileCommitted, OperationState.MappingCommitted)]
    [InlineData(OperationState.Planned, OperationState.ExistingVerified)]
    [InlineData(OperationState.ExistingVerified, OperationState.MappingCommitted)]
    [InlineData(OperationState.MappingCommitted, OperationState.BackupVerified)]
    [InlineData(OperationState.BackupVerified, OperationState.CleanupEligible)]
    [InlineData(OperationState.SourceRestored, OperationState.CleanupEligible)]
    [InlineData(OperationState.CleanupEligible, OperationState.CleanupIntent)]
    [InlineData(OperationState.CleanupIntent, OperationState.SourceQuarantined)]
    [InlineData(OperationState.Copying, OperationState.Cancelled)]
    [InlineData(OperationState.FileCommitted, OperationState.NeedsRecovery)]
    [InlineData(OperationState.Planned, OperationState.Conflict)]
    [InlineData(OperationState.ExistingVerified, OperationState.NeedsRescan)]
    [InlineData(OperationState.CopyIntent, OperationState.Failed)]
    public void DocumentedTransitions_AreAllowed(OperationState from, OperationState to) =>
        Assert.True(OperationStateMachine.CanTransition(from, to));

    [Theory]
    [InlineData(OperationState.Planned, OperationState.SourceQuarantined)]
    [InlineData(OperationState.Planned, OperationState.MappingCommitted)]
    [InlineData(OperationState.Copying, OperationState.BackupVerified)]
    [InlineData(OperationState.MappingCommitted, OperationState.CleanupEligible)]
    [InlineData(OperationState.Failed, OperationState.CopyIntent)]
    [InlineData(OperationState.Cancelled, OperationState.CleanupIntent)]
    [InlineData(OperationState.NeedsRecovery, OperationState.CleanupIntent)]
    [InlineData(OperationState.SourceQuarantined, OperationState.Failed)]
    [InlineData(OperationState.Planned, OperationState.Planned)]
    [InlineData((OperationState)999, OperationState.CopyIntent)]
    public void UnsafeTransitions_AreRejected(OperationState from, OperationState to) =>
        Assert.Throws<InvalidOperationException>(() => OperationStateMachine.RequireTransition(from, to));
}
