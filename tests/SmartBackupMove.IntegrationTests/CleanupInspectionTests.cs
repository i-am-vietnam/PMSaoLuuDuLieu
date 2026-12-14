using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Recovery;

namespace SmartBackupMove.IntegrationTests;

public class CleanupInspectionTests
{
    [Theory]
    [InlineData("source",true,false,"Chưa dọn")]
    [InlineData("quarantine",false,true,"Đã vào quarantine")]
    [InlineData("different",false,false,"Dừng kiểm tra")]
    public async Task CleanupRestart_OnlyObservesIdentityAndNeverContinuesMove(string scenario,bool original,bool quarantined,string message)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        var snapshot=await BaselineBackupTests.Read(destination);
        var mapping=Assert.Single(snapshot.Mappings); var operation=Guid.NewGuid();
        var q=Path.Combine(source,"quarantine-fixture",operation.ToString(),"file.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(q)!);
        if(scenario=="quarantine") File.Move(Path.Combine(source,"file.txt"),q,false);
        if(scenario=="different")
        {
            File.Move(Path.Combine(source,"file.txt"),Path.Combine(workspace.RootPath,"original-kept.txt"),false);
            await File.WriteAllTextAsync(Path.Combine(source,"file.txt"),"new source"); await File.WriteAllTextAsync(q,"different");
        }
        using(var raw=CatalogRecoveryTests.OpenRaw(Path.Combine(destination,".smartbackup")))
            CatalogRecoveryTests.Execute(raw,$"INSERT INTO CleanupOperations(OperationId,MappingId,OriginalRelativePath,QuarantinePath,SourceVolumeId,SourceFileId,State,ConfirmedUtc,VerifiedUtc) VALUES('{operation}','{mapping.MappingId}','file.txt','{q.Replace("'","''")}','{plan.Actions[0].Source.VolumeId}','{mapping.SourceFileId}','CleanupIntent','2026-12-12T00:00:00Z',NULL);");
        var before=BackupStoreTests.Capture(workspace.RootPath);
        var report=await new RecoveryService(destination).InspectAsync(CancellationToken.None);
        var item=Assert.Single(report.Items.Where(i=>i.Kind==RecoveryKind.Cleanup));
        Assert.Equal(original,item.SourceMatches); Assert.Equal(quarantined,item.QuarantineMatches);
        Assert.Contains(message,item.Description); Assert.Empty(item.Actions); Assert.True(report.BlocksBackup);
        Assert.Equal(before,BackupStoreTests.Capture(workspace.RootPath));
    }
}
