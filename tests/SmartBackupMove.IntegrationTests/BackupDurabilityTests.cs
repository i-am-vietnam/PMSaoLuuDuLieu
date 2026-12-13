using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class BackupDurabilityTests
{
    [Theory]
    [InlineData("manifest")]
    [InlineData("manifest-transaction")]
    public async Task ManifestFailure_JobRemainsIncompleteAndDurabilityFlagIsZero(string fault)
    {
        using var workspace=new TemporaryWorkspace();
        var (_,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var result=await new BackupExecutor(new PersistenceFaultIO(destination,fault)).ExecuteAsync(plan,null,CancellationToken.None);
        Assert.False(result.IsComplete);
        Assert.False(result.ManifestDurable);
        Assert.Equal(OperationState.MappingCommitted,Assert.Single(result.Files).State);
        await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var snapshot=await (await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None)).ReadAsync(CancellationToken.None);
        var job=Assert.Single(snapshot.Jobs);
        Assert.False(job.ManifestDurable);
        Assert.Equal(OperationState.NeedsRecovery,job.Status);
        Assert.Single(snapshot.Mappings);
    }

    [Theory]
    [InlineData("journal")]
    [InlineData("mapping")]
    public async Task SqliteFault_NeverReportsUncommittedMappingAsSuccess(string fault)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var before=SafeCopyTests.Hash(Path.Combine(source,"file.txt"));
        var result=await new BackupExecutor(new PersistenceFaultIO(destination,fault)).ExecuteAsync(plan,null,CancellationToken.None);
        Assert.False(result.IsComplete);
        Assert.NotEqual(OperationState.MappingCommitted,Assert.Single(result.Files).State);
        Assert.Equal(before,SafeCopyTests.Hash(Path.Combine(source,"file.txt")));
        if(fault=="journal") Assert.Empty(Directory.EnumerateFiles(Path.Combine(destination,".smartbackup","staging")));
        else {Assert.Equal(OperationState.NeedsRecovery,result.Files[0].State); Assert.True(File.Exists(Path.Combine(destination,"file.txt")));}
        await SafeCopyTests.AssertNoMappings(destination);
    }

    [Fact]
    public async Task CopyIntentAndFinalPathAreCommittedBeforeFilesystemEffects()
    {
        using var workspace=new TemporaryWorkspace();
        var (_,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var result=await new BackupExecutor(new OrderCheckingIO(destination)).ExecuteAsync(plan,null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error);
    }

    [Fact]
    public async Task FinalWriteAttemptAfterRename_IsBlockedAndRecordedForRecovery()
    {
        using var workspace=new TemporaryWorkspace();
        var (_,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var result=await new BackupExecutor(new PersistenceFaultIO(destination,"final-corrupt")).ExecuteAsync(plan,null,CancellationToken.None);
        Assert.Equal(OperationState.NeedsRecovery,Assert.Single(result.Files).State);
        await SafeCopyTests.AssertNoMappings(destination);
    }

    [Fact]
    public async Task WrongDestinationVolumeBeforeStart_DoesNotCreateStore()
    {
        using var workspace=new TemporaryWorkspace();
        var (_,destination,plan)=await SafeCopyTests.Fixture(workspace);
        plan=plan with {DestinationRootIdentity=plan.DestinationRootIdentity with {VolumeId="different-volume"}};
        var result=await new BackupExecutor().ExecuteAsync(plan,null,CancellationToken.None);
        Assert.False(result.IsComplete);
        Assert.Contains("NeedsRescan",result.Error);
        Assert.False(Directory.Exists(Path.Combine(destination,".smartbackup")));
    }

    [Fact]
    public async Task DestinationVolumeChangesBeforeCommit_KeepsStagingAndDoesNotMap()
    {
        using var workspace=new TemporaryWorkspace();
        var (_,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var result=await new BackupExecutor(new ChangedVolumeIO(destination)).ExecuteAsync(plan,null,CancellationToken.None);
        Assert.Equal(OperationState.NeedsRescan,Assert.Single(result.Files).State);
        Assert.False(File.Exists(Path.Combine(destination,"file.txt")));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(destination,".smartbackup","staging")));
        await SafeCopyTests.AssertNoMappings(destination);
    }

    [Fact]
    public async Task SecondRunWithDifferentRootCasing_UsesAcceptedCatalogRoots()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        Assert.True((await new BackupExecutor().ExecuteAsync(plan,null,CancellationToken.None)).IsComplete);
        var second=(await SafeCopyTests.Plan(source.ToUpperInvariant(),destination.ToUpperInvariant())).Plan;
        var result=await new BackupExecutor().ExecuteAsync(second,null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error);
        Assert.False(Assert.Single(result.Files).CreatedNewFile);
        await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var catalog=await (await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None)).ReadAsync(CancellationToken.None);
        var manifest=await new ManifestStore(session).ReadAsync(result.JobId,CancellationToken.None);
        Assert.Equal(catalog.Roots.Single(r=>r.RootId==manifest.SourceRoot.RootId),manifest.SourceRoot);
        Assert.Equal(catalog.Roots.Single(r=>r.RootId==manifest.DestinationRoot.RootId),manifest.DestinationRoot);
    }

    [Fact]
    public async Task DisposeAsync_ReturnsToCallerWhileSessionGateIsBusy()
    {
        using var workspace=new TemporaryWorkspace();
        var root=WindowsFixture.CreateRoot(workspace,"destination");
        var session=await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held=session.RunIoAsync(async ()=>{entered.SetResult(); await release.Task; return true;},CancellationToken.None);
        await entered.Task;
        var timeout=Task.Run(async ()=>{await Task.Delay(TimeSpan.FromSeconds(2)); release.TrySetResult();});
        try
        {
            var disposing=session.DisposeAsync();
            Assert.False(release.Task.IsCompleted); // DisposeAsync không chặn caller chờ gate.
            Assert.False(disposing.IsCompleted);
            release.TrySetResult(); await held; await disposing;
            await Assert.ThrowsAsync<ObjectDisposedException>(()=>session.RunAsync(()=>true,CancellationToken.None));
        }
        finally {release.TrySetResult(); await held; await session.DisposeAsync(); await timeout;}
    }

    private sealed class ChangedVolumeIO(string root) : BackupFileIO
    {
        public override FileIdentity ReadRootIdentity(string path,CancellationToken ct)
        {
            var identity=base.ReadRootIdentity(path,ct);
            return path.Equals(root,StringComparison.OrdinalIgnoreCase) && Directory.EnumerateFiles(Path.Combine(root,".smartbackup","staging")).Any()
                ? identity with {VolumeId="fixture-replaced-volume"} : identity;
        }
    }
    private sealed class OrderCheckingIO(string root) : BackupFileIO
    {
        public override FileStream CreateStaging(string path)
        {
            using var raw=CatalogRecoveryTests.OpenRaw(Path.Combine(root,".smartbackup"));
            Assert.Equal("CopyIntent",CatalogRecoveryTests.Scalar(raw,"SELECT State FROM Operations;"));
            return base.CreateStaging(path);
        }
        public override void MoveNoReplace(string source,string destination)
        {
            using var raw=CatalogRecoveryTests.OpenRaw(Path.Combine(root,".smartbackup"));
            Assert.Equal("StagingVerified",CatalogRecoveryTests.Scalar(raw,"SELECT State FROM Operations;"));
            Assert.Equal(Path.GetRelativePath(root,destination),CatalogRecoveryTests.Scalar(raw,"SELECT FinalRelativePath FROM Operations;"));
            base.MoveNoReplace(source,destination);
        }
    }
    private sealed class PersistenceFaultIO(string root,string fault) : BackupFileIO
    {
        private bool injected;
        public override DestinationCapacity GetCapacity(string path)
        {
            if(!injected && Directory.Exists(Path.Combine(root,".smartbackup")) && fault is "journal" or "mapping")
            {
                injected=true;
                using var raw=CatalogRecoveryTests.OpenRaw(Path.Combine(root,".smartbackup"));
                CatalogRecoveryTests.Execute(raw,fault=="journal"
                    ? "CREATE TRIGGER FixtureJournalFault BEFORE UPDATE ON Operations WHEN NEW.State='CopyIntent' BEGIN SELECT RAISE(ABORT,'fixture journal fault'); END;"
                    : "CREATE TRIGGER FixtureMappingFault BEFORE INSERT ON SourceMappings BEGIN SELECT RAISE(ABORT,'fixture mapping fault'); END;");
            }
            return base.GetCapacity(path);
        }
        public override void MoveNoReplace(string source,string destination)
        {
            base.MoveNoReplace(source,destination);
            if(fault=="final-corrupt") {File.WriteAllText(destination,"xyz"); return;}
            if(fault is not ("manifest" or "manifest-transaction")) return;
            using var raw=CatalogRecoveryTests.OpenRaw(Path.Combine(root,".smartbackup"));
            if(fault=="manifest-transaction")
                CatalogRecoveryTests.Execute(raw,"CREATE TRIGGER FixtureManifestFlagFault BEFORE UPDATE ON Jobs WHEN NEW.ManifestDurable=1 BEGIN SELECT RAISE(ABORT,'fixture durability transaction fault'); END;");
            else
            {
                var job=(string)CatalogRecoveryTests.Scalar(raw,"SELECT JobId FROM Jobs LIMIT 1;");
                Directory.CreateDirectory(Path.Combine(root,".smartbackup","manifests",job+".json"));
            }
        }
    }
}
