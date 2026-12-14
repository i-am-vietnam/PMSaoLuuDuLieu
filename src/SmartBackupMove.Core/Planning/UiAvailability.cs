using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Planning;

public sealed record UiAvailability(bool CanScan, bool CanExport, bool CanBackup,
    bool CanRecover, bool CanRestore, bool CanSelectMove, bool CanCleanup, bool CanCancel)
{
    public static UiAvailability Evaluate(BackupRequest request, BackupPlan? plan, bool isCurrent,
        bool busy, bool recoveryPending, BackupExecutionResult? completedJob, bool moveFeatureVerified)
    {
        var canSelectMove = !busy && !recoveryPending && moveFeatureVerified;
        var canCleanup = canSelectMove && request.Mode == BackupMode.Move &&
            plan is { IsExecutable: true } && completedJob is { IsComplete: true, ManifestDurable: true } &&
            MatchesCompletedJobRequest(request, plan);
        return new(
            !busy && request.SourceRoot.Length > 0 && request.DestinationRoot.Length > 0,
            !busy && isCurrent && plan is not null,
            BackupAvailability.CanStart(plan, isCurrent, busy, recoveryPending),
            !busy && request.DestinationRoot.Length > 0,
            !busy, canSelectMove, canCleanup, busy);
    }

    // Chọn Move sau Backup là xác nhận riêng; đổi roots/bộ lọc không được dùng lại job cũ.
    public static bool MatchesCompletedJobRequest(BackupRequest request, BackupPlan plan) =>
        request.SourceRoot == plan.Request.SourceRoot && request.DestinationRoot == plan.Request.DestinationRoot &&
        request.Filters.SequenceEqual(plan.Request.Filters);
}
