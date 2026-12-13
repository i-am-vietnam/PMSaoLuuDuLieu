using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Recovery;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class PartialManifestTests
{
    [Fact]
    public async Task PartialPublication_ExcludesMissingMappingAfterExplicitInvalidation()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await PlanningServiceTests.Write(source,"other.txt","other bytes");
        await RecoveryInspectionTests.Crash(workspace,source,destination,"backup","AfterMapping2");
        var service=new RecoveryService(destination);
        await service.ReconcileStoreAsync(CancellationToken.None);
        File.Move(Path.Combine(destination,"file.txt"),Path.Combine(workspace.RootPath,"kept.txt"),false);
        var report=await service.InspectAsync(CancellationToken.None);
        var job=Assert.Single(report.Items.Where(i=>i.Kind==RecoveryKind.IncompleteJob));
        Assert.False((await service.ExecuteAsync(RecoveryAction.FinalizePartialManifest,job.JobId,null,null,CancellationToken.None)).Succeeded);
        var missing=Assert.Single(report.Items.Where(i=>i.Kind==RecoveryKind.MissingLocation));
        Assert.True((await service.ExecuteAsync(RecoveryAction.InvalidateLocation,missing.JobId,null,missing.LocationId,CancellationToken.None)).Succeeded);
        var published=await service.ExecuteAsync(RecoveryAction.FinalizePartialManifest,job.JobId,null,null,CancellationToken.None);
        Assert.True(published.Succeeded,published.Error);
        var snapshot=await BaselineBackupTests.Read(destination); var saved=Assert.Single(snapshot.Jobs);
        await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var manifest=await new ManifestStore(session).ReadPartialAsync(saved.JobId,saved.PartialManifestId!.Value,CancellationToken.None);
        Assert.Equal("other.txt",Assert.Single(manifest.Mappings).SourceRelativePath);
        Assert.Contains(manifest.Errors,e=>e.Contains("file.txt",StringComparison.Ordinal));
        Assert.False(saved.ManifestDurable);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailureAfterDurablePartialPublication_DoesNotClaimResolution(bool cancel)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await RecoveryInspectionTests.Crash(workspace,source,destination,"backup","AfterMapping");
        using var cts=new CancellationTokenSource();
        var service=new RecoveryService(destination,new PublicationFaultIO(cancel,cts));
        var job=Assert.Single((await service.ReconcileStoreAsync(CancellationToken.None)).Items.Where(i=>i.Kind==RecoveryKind.IncompleteJob));
        if(cancel) await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.ExecuteAsync(RecoveryAction.FinalizePartialManifest,job.JobId,null,null,cts.Token));
        else Assert.False((await service.ExecuteAsync(RecoveryAction.FinalizePartialManifest,job.JobId,null,null,cts.Token)).Succeeded);
        var snapshot=await BaselineBackupTests.Read(destination);
        Assert.False(Assert.Single(snapshot.Jobs).RecoveryResolved); Assert.Null(snapshot.Jobs[0].PartialManifestId);
        Assert.False(snapshot.Jobs[0].ManifestDurable);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(destination,".smartbackup","manifests"),"*.partial.*.json"));
    }

    [Fact]
    public async Task PartialPublication_DoesNotOverwriteDiagnosticManifest()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await PlanningServiceTests.Write(source,"second.txt","different");
        var result=await new BackupExecutor(new SecondFileFaultIO()).ExecuteAsync((await SafeCopyTests.Plan(source,destination)).Plan,null,CancellationToken.None);
        Assert.False(result.IsComplete);
        var diagnostic=Path.Combine(destination,".smartbackup","manifests",result.JobId+".json");
        var hash=SafeCopyTests.Hash(diagnostic);
        var service=new RecoveryService(destination);
        var op=Assert.Single((await service.InspectAsync(CancellationToken.None)).Items.Where(i=>i.Kind==RecoveryKind.InterruptedOperation && i.State==OperationState.Failed));
        Assert.True((await service.ExecuteAsync(RecoveryAction.MarkOrphaned,result.JobId,op.OperationId,null,CancellationToken.None)).Succeeded);
        var partial=await service.ExecuteAsync(RecoveryAction.FinalizePartialManifest,result.JobId,null,null,CancellationToken.None);
        Assert.True(partial.Succeeded,partial.Error);
        Assert.Equal(hash,SafeCopyTests.Hash(diagnostic)); Assert.NotEqual(diagnostic,partial.ManifestPath);
    }
    private sealed class PublicationFaultIO(bool cancel,CancellationTokenSource cts) : BackupFileIO
    {
        public override void Checkpoint(string point,Guid operationId)
        {if(point=="PartialManifestPublished") {if(cancel) cts.Cancel(); else throw new IOException("fixture publication state fault");}}
    }
    private sealed class SecondFileFaultIO : BackupFileIO
    {
        private int count;
        public override DestinationCapacity GetCapacity(string root)
        {if(++count==4) throw new IOException("fixture second file fault"); return base.GetCapacity(root);}
    }
}
