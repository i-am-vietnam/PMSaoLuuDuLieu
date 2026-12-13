using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Planning;

public static class BackupAvailability
{
    public static bool CanStart(BackupPlan? plan, bool isCurrent, bool busy,bool recoveryPending=false) =>
        !busy && !recoveryPending && isCurrent && plan is {IsExecutable:true, Request.Mode:BackupMode.Backup};
}
