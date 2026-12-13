using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

public class BackupAvailabilityTests
{
    [Fact]
    public void PendingRecovery_DoesNotAllowBackup() => Assert.False(BackupAvailability.CanStart(Plan(),true,false,recoveryPending:true));
    [Fact]
    public void CompleteCurrentBackupPlan_AllowsConfirmation() => Assert.True(BackupAvailability.CanStart(Plan(),true,false));
    [Fact]
    public void IncompleteStaleBusyOrMovePlan_DoesNotAllowBackup()
    {
        var plan = Plan();
        Assert.False(BackupAvailability.CanStart(null,true,false));
        Assert.False(BackupAvailability.CanStart(plan,false,false));
        Assert.False(BackupAvailability.CanStart(plan,true,true));
        Assert.False(BackupAvailability.CanStart(plan with {ScanComplete=false},true,false));
        Assert.False(BackupAvailability.CanStart(plan with {Request=plan.Request with {Mode=BackupMode.Move}},true,false));
    }
    private static BackupPlan Plan() => new(Guid.NewGuid(),new string('a',64),new(@"C:\source",@"C:\dest",BackupMode.Backup,[]),[],true,DateTimeOffset.UtcNow);
}
