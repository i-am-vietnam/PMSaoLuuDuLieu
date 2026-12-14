using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Planning;

public static class OperationStateMachine
{
    public static bool CanTransition(ActionKind action, OperationState from, OperationState to) =>
        CanTransition(from,to) && (to switch
        {
            OperationState.CopyIntent => action is ActionKind.CopyNew or ActionKind.KeepBothVersion,
            OperationState.ExistingVerified => action is ActionKind.ReuseExisting or ActionKind.ReusePlanned,
            _ => true
        });

    public static bool CanTransition(OperationState from, OperationState to)
    {
        if (!Enum.IsDefined(from) || !Enum.IsDefined(to) || from == to ||
            from is OperationState.SourceQuarantined or OperationState.NeedsRescan or OperationState.Conflict or
                OperationState.Failed or OperationState.Cancelled or OperationState.NeedsRecovery)
            return false;
        if (to is OperationState.NeedsRescan or OperationState.Conflict or OperationState.Failed or OperationState.Cancelled or OperationState.NeedsRecovery)
            return true;
        return (from, to) is
            (OperationState.Planned, OperationState.CopyIntent or OperationState.ExistingVerified) or
            (OperationState.CopyIntent, OperationState.Copying) or
            (OperationState.Copying, OperationState.StagingVerified) or
            (OperationState.StagingVerified, OperationState.FileCommitted) or
            (OperationState.FileCommitted or OperationState.ExistingVerified, OperationState.MappingCommitted) or
            (OperationState.MappingCommitted, OperationState.BackupVerified) or
            (OperationState.BackupVerified or OperationState.SourceRestored, OperationState.CleanupEligible) or
            (OperationState.CleanupEligible, OperationState.CleanupIntent) or
            (OperationState.CleanupIntent, OperationState.SourceQuarantined);
    }

    public static void RequireTransition(OperationState from, OperationState to)
    {
        if (!CanTransition(from, to))
            throw new InvalidOperationException($"Không được chuyển trạng thái {from} → {to}.");
    }
}
