using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Recovery;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class RecoveryBoundaryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RootReplacedAfterInspect_RefusesBeforeAnyReplacementStoreWrite(bool action)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await RecoveryInspectionTests.Crash(workspace,source,destination,"backup","AfterStagingVerified");
        var op=Assert.Single((await new RecoveryService(destination).InspectAsync(CancellationToken.None)).Items.Where(i=>i.OperationId is not null));
        var replacement=Path.Combine(workspace.RootPath,"replacement"); Directory.CreateDirectory(replacement);
        await using(var session=await BackupStoreSession.OpenForBackupAsync(replacement,CancellationToken.None))
            await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None);
        foreach(var name in new[]{"staging","manifests"})
            Directory.Move(Path.Combine(replacement,".smartbackup",name),Path.Combine(workspace.RootPath,"kept-"+name));
        var before=BackupStoreTests.Capture(replacement).Select(p=>p.Replace(replacement,destination,StringComparison.OrdinalIgnoreCase)).ToArray();
        var io=new ReplaceRootIO(destination,replacement,Path.Combine(workspace.RootPath,"original-root"));
        var service=new RecoveryService(destination,io);
        if(action) Assert.False((await service.ExecuteAsync(RecoveryAction.ResumeStaging,op.JobId,op.OperationId,null,CancellationToken.None)).Succeeded);
        else Assert.NotNull((await service.ReconcileStoreAsync(CancellationToken.None)).Error);
        Assert.True(io.Replaced);
        Assert.Equal(before,BackupStoreTests.Capture(destination));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopyingStage_FlushMustSucceedBeforePromotionOrRename(bool failFlush)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await RecoveryInspectionTests.Crash(workspace,source,destination,"backup","DuringCopy");
        var report=await new RecoveryService(destination).ReconcileStoreAsync(CancellationToken.None);
        var op=Assert.Single(report.Items.Where(i=>i.OperationId is not null));
        Assert.Equal(OperationState.Copying,op.State);
        // Mô phỏng toàn bytes đã vào OS cache, chưa có Flush(true), giữ nguyên staging identity.
        await File.WriteAllTextAsync(Path.Combine(destination,".smartbackup","staging",op.OperationId+".tmp"),"abc");
        var io=new FlushIO(failFlush);
        var result=await new RecoveryService(destination,io).ExecuteAsync(RecoveryAction.ResumeStaging,op.JobId,op.OperationId,null,CancellationToken.None);
        Assert.Equal(!failFlush,result.Succeeded);
        Assert.True(io.Flushed);
        var snapshot=await BaselineBackupTests.Read(destination);
        if(failFlush)
        {
            Assert.Contains("flush fault",result.Error); Assert.Empty(snapshot.Mappings);
            Assert.Equal(OperationState.Copying,Assert.Single(snapshot.Operations).State);
            Assert.True(File.Exists(Path.Combine(destination,".smartbackup","staging",op.OperationId+".tmp")));
            Assert.False(File.Exists(Path.Combine(destination,"file.txt")));
        }
        else Assert.Single(snapshot.Mappings);
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(source,"file.txt")));
    }

    private sealed class ReplaceRootIO(string root,string replacement,string kept) : BackupFileIO
    {
        internal bool Replaced {get;private set;}
        public override void Checkpoint(string point,Guid operationId)
        {
            if(point!="RecoveryAfterInspect") return;
            Directory.Move(root,kept); Directory.Move(replacement,root); Replaced=true;
        }
    }
    private sealed class FlushIO(bool fail) : BackupFileIO
    {
        internal bool Flushed {get;private set;}
        public override void FlushRecoveryToDisk(FileStream stream)
        {Flushed=true; if(fail) throw new IOException("flush fault"); stream.Flush(true);}
        public override void MoveNoReplace(string source,string destination)
        {Assert.True(Flushed); base.MoveNoReplace(source,destination);}
    }
}
