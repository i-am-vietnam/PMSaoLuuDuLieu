using System.Collections.Immutable;

namespace SmartBackupMove.Core.Models;

public sealed record BackupPlan(
    Guid PlanId,
    string PlanDigest,
    BackupRequest Request,
    ImmutableArray<PlannedFileAction> Actions,
    bool ScanComplete,
    DateTimeOffset CreatedUtc)
{
    public ImmutableArray<BaselineEvidence> Baselines {get;init;}=[];
    public ImmutableArray<string> PossibleDuplicatePaths {get;init;}=[];
    public PlanSummary Summary { get; init; } = new(0, 0, 0, 0);
    public FileIdentity SourceRootIdentity { get; init; } = new("", "");
    public FileIdentity DestinationRootIdentity { get; init; } = new("", "");
    // Đây là tính hợp lệ của kế hoạch; P1 không có dịch vụ thực thi.
    public bool IsExecutable => ScanComplete && Actions.All(a => a.Kind is not (ActionKind.Blocked or ActionKind.Conflict));
}
