using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Recovery;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class RecoveryActionTests
{
    [Theory]
    [InlineData("AfterRename",RecoveryAction.AdoptFinal)]
    [InlineData("AfterStagingVerified",RecoveryAction.ResumeStaging)]
    public async Task ExplicitRecovery_CommitsOwnedFileAndPublishesPartialManifest(string point,RecoveryAction action)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await RecoveryInspectionTests.Crash(workspace,source,destination,"backup",point);
        var service=new RecoveryService(destination);
        var report=await service.ReconcileStoreAsync(CancellationToken.None);
        var op=Assert.Single(report.Items.Where(i=>i.Kind==RecoveryKind.InterruptedOperation));
        var recovered=await service.ExecuteAsync(action,op.JobId,op.OperationId,null,CancellationToken.None);
        Assert.True(recovered.Succeeded,recovered.Error);
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(destination,"file.txt")));
        var published=await service.ExecuteAsync(RecoveryAction.FinalizePartialManifest,op.JobId,null,null,CancellationToken.None);
        Assert.True(published.Succeeded,published.Error);
        var snapshot=await BaselineBackupTests.Read(destination);
        var job=Assert.Single(snapshot.Jobs);
        Assert.True(job.RecoveryResolved); Assert.False(job.ManifestDurable);
        Assert.NotNull(job.PartialManifestId);
        Assert.Null(BaselineHistory.Latest(snapshot,job.SourceRootId,"file.txt"));
        await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var manifest=await new ManifestStore(session).ReadPartialAsync(job.JobId,job.PartialManifestId!.Value,CancellationToken.None);
        Assert.True(manifest.IsPartial); Assert.False(manifest.ScanComplete); Assert.NotEmpty(manifest.Errors);
        Assert.Single(manifest.Mappings);
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(source,"file.txt")));
    }

    [Theory]
    [InlineData(RecoveryAction.DiscardStaging)]
    [InlineData(RecoveryAction.MarkOrphaned)]
    public async Task ExplicitAbandon_OnlyAffectsSelectedOperation(RecoveryAction action)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await RecoveryInspectionTests.Crash(workspace,source,destination,"backup","AfterStagingVerified");
        var service=new RecoveryService(destination);
        var op=Assert.Single((await service.ReconcileStoreAsync(CancellationToken.None)).Items.Where(i=>i.OperationId is not null));
        var staging=Path.Combine(destination,".smartbackup","staging",op.OperationId+".tmp");
        var other=Path.Combine(destination,".smartbackup","staging",Guid.NewGuid()+".tmp");
        await File.WriteAllTextAsync(other,"other operation");
        var result=await service.ExecuteAsync(action,op.JobId,op.OperationId,null,CancellationToken.None);
        Assert.True(result.Succeeded,result.Error);
        Assert.Equal(action==RecoveryAction.MarkOrphaned,File.Exists(staging));
        Assert.Equal("other operation",await File.ReadAllTextAsync(other));
        Assert.True((await service.ExecuteAsync(RecoveryAction.AcknowledgeJob,op.JobId,null,null,CancellationToken.None)).Succeeded);
        Assert.False((await service.InspectAsync(CancellationToken.None)).BlocksBackup);
    }

    [Theory]
    [InlineData(RecoveryAction.DiscardStaging)]
    [InlineData(RecoveryAction.ResumeStaging)]
    [InlineData(RecoveryAction.AdoptFinal)]
    public async Task ReplacedFileWithSameBytes_IsNotOwnedByOperation(RecoveryAction action)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await RecoveryInspectionTests.Crash(workspace,source,destination,"backup",action==RecoveryAction.AdoptFinal ? "AfterRename" : "AfterStagingVerified");
        var service=new RecoveryService(destination);
        var op=Assert.Single((await service.ReconcileStoreAsync(CancellationToken.None)).Items.Where(i=>i.OperationId is not null));
        var path=action==RecoveryAction.AdoptFinal ? Path.Combine(destination,"file.txt") : Path.Combine(destination,".smartbackup","staging",op.OperationId+".tmp");
        File.Move(path,Path.Combine(workspace.RootPath,"original-kept.txt"),false);
        await File.WriteAllTextAsync(path,"abc");
        var result=await service.ExecuteAsync(action,op.JobId,op.OperationId,null,CancellationToken.None);
        Assert.False(result.Succeeded); Assert.NotNull(result.Error);
        Assert.Equal("abc",await File.ReadAllTextAsync(path));
        Assert.Empty((await BaselineBackupTests.Read(destination)).Mappings);
    }

    [Fact]
    public async Task CancelledJob_WithCommittedMappings_CanOnlyExportVerifiedPartial()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await PlanningServiceTests.Write(source,"second.txt","other");
        using var cts=new CancellationTokenSource();
        var result=await new BackupExecutor(new CancelAfterMappingIO(cts)).ExecuteAsync((await SafeCopyTests.Plan(source,destination)).Plan,null,cts.Token);
        Assert.False(result.IsComplete); Assert.Single(result.Files.Where(f=>f.MappingId is not null));
        var service=new RecoveryService(destination);
        var report=await service.InspectAsync(CancellationToken.None);
        Assert.Contains(report.Items,i=>i.Kind==RecoveryKind.IncompleteJob && i.JobId==result.JobId);
        var pending=Assert.Single(report.Items.Where(i=>i.Kind==RecoveryKind.InterruptedOperation && i.State==OperationState.Cancelled));
        Assert.True((await service.ExecuteAsync(RecoveryAction.MarkOrphaned,result.JobId,pending.OperationId,null,CancellationToken.None)).Succeeded);
        var publication=await service.ExecuteAsync(RecoveryAction.FinalizePartialManifest,result.JobId,null,null,CancellationToken.None);
        Assert.True(publication.Succeeded,publication.Error);
        var snapshot=await BaselineBackupTests.Read(destination); var job=Assert.Single(snapshot.Jobs);
        Assert.True(job.RecoveryResolved); Assert.False(job.ManifestDurable);
        Assert.Equal(OperationState.Cancelled,job.Status);
        Assert.Single(snapshot.Mappings);
    }

    [Fact]
    public async Task MissingCommittedFile_IsOnlyInvalidatedByUserAction()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        File.Move(Path.Combine(destination,"file.txt"),Path.Combine(workspace.RootPath,"kept.txt"),false);
        var before=BackupStoreTests.Capture(destination);
        var service=new RecoveryService(destination);
        var missing=Assert.Single((await service.InspectAsync(CancellationToken.None)).Items.Where(i=>i.Kind==RecoveryKind.MissingLocation));
        Assert.Equal(before,BackupStoreTests.Capture(destination));
        Assert.Equal(LocationState.Committed,Assert.Single((await BaselineBackupTests.Read(destination)).Locations).State);
        var result=await service.ExecuteAsync(RecoveryAction.InvalidateLocation,missing.JobId,null,missing.LocationId,CancellationToken.None);
        Assert.True(result.Succeeded,result.Error);
        var location=Assert.Single((await BaselineBackupTests.Read(destination)).Locations);
        Assert.Equal(LocationState.Invalid,location.State); Assert.True(location.RecoveryAcknowledged);
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(source,"file.txt")));
    }

    [Fact]
    public async Task WrongVolume_InspectionAndReconciliationDoNotWrite()
    {
        using var workspace=new TemporaryWorkspace();
        var (_,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        using(var raw=CatalogRecoveryTests.OpenRaw(Path.Combine(destination,".smartbackup")))
            CatalogRecoveryTests.Execute(raw,"UPDATE Roots SET VolumeId='wrong-volume' WHERE Capabilities='ReadWrite';");
        var before=BackupStoreTests.Capture(destination);
        var service=new RecoveryService(destination);
        Assert.False((await service.InspectAsync(CancellationToken.None)).VolumeMatches);
        Assert.False((await service.ReconcileStoreAsync(CancellationToken.None)).VolumeMatches);
        Assert.Equal(before,BackupStoreTests.Capture(destination));
    }

    private sealed class CancelAfterMappingIO(CancellationTokenSource cts) : BackupFileIO
    {public override void Checkpoint(string point,Guid operationId) {if(point=="AfterMapping") cts.Cancel();}}
}
