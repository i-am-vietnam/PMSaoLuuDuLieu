namespace SmartBackupMove.Core.Models;

public enum ActionKind { CopyNew, ReuseExisting, ReusePlanned, KeepBothVersion, Conflict, Blocked }

public sealed record PlannedFileAction(
    Guid ActionId,
    FileSnapshot Source,
    ActionKind Kind,
    string? TargetRelativePath,
    Guid? ExistingLocationId,
    Guid? DependsOnActionId,
    string Reason)
{
    public Guid? PreviousMappingId {get;init;}
    public VerificationState Verification { get; init; } = VerificationState.Unverified;
    public System.Collections.Immutable.ImmutableArray<ByteComparison> CandidateChecks { get; init; } = [];
}
