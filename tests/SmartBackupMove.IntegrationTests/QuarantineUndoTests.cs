using System.Text.Json;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Cleanup;
using SmartBackupMove.Infrastructure.Recovery;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.IntegrationTests;

public class QuarantineUndoTests
{
    [Fact]
    public async Task IntentBeforeRename_SourceKept_CanBeExplicitlyResolvedAfterFreshProof()
    {
        using var workspace=new TemporaryWorkspace();var f=await Fixture(workspace,"CleanupIntent");
        File.Move(f.Quarantine,Path.Combine(f.Source,"file.txt"),false);
        var report=await new RecoveryService(f.Destination).InspectAsync(CancellationToken.None);
        Assert.Contains(report.Items,i=>i.OperationId==f.Operation&&i.SourceMatches&&i.Actions.Length>0);
        var result=await new SourceQuarantineService().UndoAsync(f.Destination,f.Operation,null,CancellationToken.None);
        Assert.True(result.Succeeded,result.Error);Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(f.Source,"file.txt")));
        Assert.False((await new RecoveryService(f.Destination).InspectAsync(CancellationToken.None)).BlocksBackup);
    }
    [Fact]
    public async Task IntentBeforeRename_OccupiedQuarantineTarget_PreservesWinnerAndResolvesOnlyKeptSource()
    {
        using var workspace=new TemporaryWorkspace();var f=await Fixture(workspace,"CleanupIntent");
        File.Move(f.Quarantine,Path.Combine(f.Source,"file.txt"),false);await File.WriteAllTextAsync(f.Quarantine,"winner");
        var result=await new SourceQuarantineService().UndoAsync(f.Destination,f.Operation,null,CancellationToken.None);
        Assert.True(result.Succeeded,result.Error);Assert.Equal("winner",await File.ReadAllTextAsync(f.Quarantine));Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(f.Source,"file.txt")));
        Assert.False((await new RecoveryService(f.Destination).InspectAsync(CancellationToken.None)).BlocksBackup);
    }
    [Theory]
    [InlineData("CleanupIntent")]
    [InlineData("SourceQuarantined")]
    public async Task ExplicitUndo_RestoresOwnedBytesAndRecordsHistory(string state)
    {
        using var workspace=new TemporaryWorkspace();var f=await Fixture(workspace,state);
        var before=BackupStoreTests.Capture(workspace.RootPath);
        var report=await new RecoveryService(f.Destination).InspectAsync(CancellationToken.None);
        Assert.Equal(before,BackupStoreTests.Capture(workspace.RootPath));
        Assert.Contains(report.Items,i=>i.OperationId==f.Operation);
        var result=await new SourceQuarantineService().UndoAsync(f.Destination,f.Operation,null,CancellationToken.None);
        Assert.True(result.Succeeded,result.Error);Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(f.Source,"file.txt")));
        Assert.False(File.Exists(f.Quarantine));Assert.Equal(OperationState.SourceRestored,Assert.Single((await BaselineBackupTests.Read(f.Destination)).CleanupOperations).State);
        Assert.False((await new RecoveryService(f.Destination).InspectAsync(CancellationToken.None)).BlocksBackup);
    }
    [Fact]
    public async Task UndoOccupiedOriginal_RefusesOverwriteAndAllowsExplicitAlternative()
    {
        using var workspace=new TemporaryWorkspace();var f=await Fixture(workspace,"SourceQuarantined");
        await File.WriteAllTextAsync(Path.Combine(f.Source,"file.txt"),"winner");
        var service=new SourceQuarantineService();
        Assert.False((await service.UndoAsync(f.Destination,f.Operation,null,CancellationToken.None)).Succeeded);
        Assert.Equal("winner",await File.ReadAllTextAsync(Path.Combine(f.Source,"file.txt")));Assert.Equal("abc",await File.ReadAllTextAsync(f.Quarantine));
        var restored=await service.UndoAsync(f.Destination,f.Operation,"restored\\file.txt",CancellationToken.None);
        Assert.True(restored.Succeeded,restored.Error);Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(f.Source,"restored","file.txt")));
        Assert.Equal("winner",await File.ReadAllTextAsync(Path.Combine(f.Source,"file.txt")));
    }
    [Fact]
    public async Task InvalidMarker_RefusesWithoutTouchingSourceOrQuarantine()
    {
        using var workspace=new TemporaryWorkspace();var f=await Fixture(workspace,"SourceQuarantined");
        await File.WriteAllTextAsync(Path.Combine(f.QuarantineRoot,".smartbackup-quarantine-owner.json"),"{}");
        var before=RestoreTests.Tree(f.QuarantineRoot);
        var result=await new SourceQuarantineService().UndoAsync(f.Destination,f.Operation,null,CancellationToken.None);
        Assert.False(result.Succeeded);Assert.NotNull(result.Error);Assert.Equal(before,RestoreTests.Tree(f.QuarantineRoot));Assert.False(File.Exists(Path.Combine(f.Source,"file.txt")));
    }
    [Fact]
    public async Task FaultAfterUndoRename_IsObservedAndExplicitlyAcknowledgedOnRestart()
    {
        using var workspace=new TemporaryWorkspace();var f=await Fixture(workspace,"SourceQuarantined");
        var result=await new SourceQuarantineService(new UndoFaultIO()).UndoAsync(f.Destination,f.Operation,null,CancellationToken.None);
        Assert.False(result.Succeeded);Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(f.Source,"file.txt")));
        Assert.Equal(OperationState.UndoIntent,Assert.Single((await BaselineBackupTests.Read(f.Destination)).CleanupOperations).State);
        Assert.Contains("fixture crash",Assert.Single((await BaselineBackupTests.Read(f.Destination)).CleanupOperations).ErrorCode);
        var report=await new RecoveryService(f.Destination).InspectAsync(CancellationToken.None);
        Assert.Contains(report.Items,i=>i.OperationId==f.Operation&&i.SourceMatches&&!i.QuarantineMatches);
        var acknowledged=await new SourceQuarantineService().UndoAsync(f.Destination,f.Operation,null,CancellationToken.None);
        Assert.True(acknowledged.Succeeded,acknowledged.Error);Assert.False((await new RecoveryService(f.Destination).InspectAsync(CancellationToken.None)).BlocksBackup);
    }

    internal sealed record UndoFixture(string Source,string Destination,string QuarantineRoot,string Quarantine,Guid Operation,Guid Job,Guid Mapping);
    internal static async Task<UndoFixture> Fixture(TemporaryWorkspace workspace,string state)
    {
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);var result=await BaselineBackupTests.Run(plan);
        var snapshot=await BaselineBackupTests.Read(destination);var mapping=Assert.Single(snapshot.Mappings);var sourceRoot=snapshot.Roots.Single(r=>r.RootId==mapping.SourceRootId);
        var q=WindowsFixture.CreateRoot(workspace,"quarantine");var op=Guid.NewGuid();var opDir=Path.Combine(q,op.ToString());Directory.CreateDirectory(opDir);var file=Path.Combine(opDir,"content");
        File.Move(Path.Combine(source,"file.txt"),file,false);
        using var lease=DirectoryReadLease.Acquire(q,CancellationToken.None);var qIdentity=NativeMethods.GetInfo(lease.RootHandle,q).Identity;
        using var owner=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(destination,".smartbackup","owner.json")));
        await File.WriteAllTextAsync(Path.Combine(q,".smartbackup-quarantine-owner.json"),JsonSerializer.Serialize(new {SchemaVersion=1,StoreId=owner.RootElement.GetProperty("StoreId").GetGuid(),SourceRootIdentity=sourceRoot.Identity,QuarantineRootIdentity=qIdentity,CreatedUtc=DateTimeOffset.UtcNow}));
        using(var raw=CatalogRecoveryTests.OpenRaw(Path.Combine(destination,".smartbackup")))
            CatalogRecoveryTests.Execute(raw,$"INSERT INTO CleanupOperations(OperationId,MappingId,OriginalRelativePath,QuarantinePath,SourceVolumeId,SourceFileId,State,ConfirmedUtc,VerifiedUtc) VALUES('{op}','{mapping.MappingId}','file.txt','{file.Replace("'","''")}','{plan.SourceRootIdentity.VolumeId}','{mapping.SourceFileId}','{state}','2026-12-14T00:00:00Z','2026-12-14T00:00:00Z');");
        return new(source,destination,q,file,op,result.JobId,mapping.MappingId);
    }
    private sealed class UndoFaultIO : BackupFileIO
    {public override void Checkpoint(string point,Guid operationId) {if(point=="UndoAfterRename") throw new IOException("fixture crash after undo rename");}}
}
