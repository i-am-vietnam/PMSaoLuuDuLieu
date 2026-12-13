using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Recovery;

namespace SmartBackupMove.IntegrationTests;

public class RecoveryGateTests
{
    [Fact]
    public async Task PendingRecovery_BlocksNewPlanAndExecutorBeforeWriting()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,oldPlan)=await SafeCopyTests.Fixture(workspace);
        await RecoveryInspectionTests.Crash(workspace,source,destination,"backup","AfterMapping");
        var service=new RecoveryService(destination);
        Assert.Null((await service.ReconcileStoreAsync(CancellationToken.None)).Error);
        Assert.False((await SafeCopyTests.Plan(source,destination)).Plan.IsExecutable);
        var before=BackupStoreTests.Capture(destination);
        var result=await new BackupExecutor().ExecuteAsync(oldPlan,null,CancellationToken.None);
        Assert.False(result.IsComplete); Assert.Contains("đối soát",result.Error);
        Assert.Equal(before,BackupStoreTests.Capture(destination));
    }
}
