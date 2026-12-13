using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class BaselineSafetyTests
{
    [Fact]
    public async Task PreviousMappingFromAnotherRoot_IsRejectedInsideMappingTransaction()
    {
        using var workspace=new TemporaryWorkspace();
        var (_,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var catalog=await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None);
        var old=Assert.Single((await catalog.ReadAsync(CancellationToken.None)).Mappings);
        var data=await CatalogRecoveryTests.CreateJob(catalog,destination);
        var operation=await CatalogRecoveryTests.ExistingOperation(catalog,data.Job,"file.txt");
        var location=CatalogRecoveryTests.Location(data.Destination.RootId,"other.txt");
        var mapping=CatalogRecoveryTests.Mapping(data.Job,"file.txt") with {LocationId=location.LocationId,PreviousMappingId=old.MappingId};
        await Assert.ThrowsAsync<InvalidOperationException>(()=>catalog.CommitMappingAsync(location,mapping,operation.OperationId,CancellationToken.None));
        var snapshot=await catalog.ReadAsync(CancellationToken.None);
        Assert.Equal(old,Assert.Single(snapshot.Mappings)); Assert.Single(snapshot.Locations);
        Assert.Equal(OperationState.ExistingVerified,snapshot.Operations.Single(o=>o.OperationId==operation.OperationId).State);
    }

    [Fact]
    public async Task ExternalEditAfterPreview_IsConflictAndInvalidatesLocation()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        var next=(await SafeCopyTests.Plan(source,destination)).Plan;
        await File.WriteAllTextAsync(Path.Combine(destination,"file.txt"),"xyz");
        var result=await new BackupExecutor().ExecuteAsync(next,null,CancellationToken.None);
        Assert.False(result.IsComplete);
        Assert.Equal(OperationState.Conflict,Assert.Single(result.Files).State);
        var snapshot=await BaselineBackupTests.Read(destination);
        Assert.Equal(OperationState.Conflict,snapshot.Jobs.Single(j=>j.JobId==result.JobId).Status);
        Assert.Equal(LocationState.Invalid,Assert.Single(snapshot.Locations).State);
        Assert.Single(snapshot.Mappings);
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(source,"file.txt")));
        Assert.Equal("xyz",await File.ReadAllTextAsync(Path.Combine(destination,"file.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewSuccessfulBaselineAfterPreview_RejectsBeforeAnyDataWrite(bool hadBaseline)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        if(hadBaseline) await BaselineBackupTests.Run(plan);
        var stale=(await SafeCopyTests.Plan(source,destination)).Plan;
        await BaselineBackupTests.Run((await SafeCopyTests.Plan(source,destination)).Plan);
        var before=BaselineBackupTests.Tree(destination);
        var result=await new BackupExecutor().ExecuteAsync(stale,null,CancellationToken.None);
        Assert.False(result.IsComplete); Assert.Contains("NeedsRescan",result.Error);
        Assert.Empty(result.Files);
        Assert.Equal(before,BaselineBackupTests.Tree(destination));
    }

    [Fact]
    public async Task MissingBaseline_DoesNotSilentlyReplaceIt()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        File.Move(Path.Combine(destination,"file.txt"),Path.Combine(workspace.RootPath,"kept-outside.txt"),false);
        var next=(await SafeCopyTests.Plan(source,destination)).Plan;
        Assert.Equal(ActionKind.Blocked,Assert.Single(next.Actions).Kind);
        Assert.False(next.IsExecutable);
    }

    [Fact]
    public async Task BaselineIsHeldStableUntilNewMappingCommits()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        await File.WriteAllTextAsync(Path.Combine(source,"file.txt"),"new data");
        var io=new BaselineWriterIO(Path.Combine(destination,"file.txt"));
        var result=await new BackupExecutor(io).ExecuteAsync((await SafeCopyTests.Plan(source,destination)).Plan,null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error); Assert.True(io.Blocked);
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(destination,"file.txt")));
    }

    [Fact]
    public async Task MappingRollback_DoesNotAdvanceHistory()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        var old=Assert.Single((await BaselineBackupTests.Read(destination)).Mappings);
        await File.WriteAllTextAsync(Path.Combine(source,"file.txt"),"new data");
        var next=(await SafeCopyTests.Plan(source,destination)).Plan;
        var result=await new BackupExecutor(new MappingFaultIO(destination)).ExecuteAsync(next,null,CancellationToken.None);
        Assert.False(result.IsComplete); Assert.Equal(OperationState.NeedsRecovery,Assert.Single(result.Files).State);
        Assert.Equal(old,Assert.Single((await BaselineBackupTests.Read(destination)).Mappings));
    }

    [Fact]
    public async Task SourceAbsent_KeepsDestinationAndAllHistory()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        var old=Assert.Single((await BaselineBackupTests.Read(destination)).Mappings);
        File.Move(Path.Combine(source,"file.txt"),Path.Combine(workspace.RootPath,"source-kept.txt"),false);
        var result=await BaselineBackupTests.Run((await SafeCopyTests.Plan(source,destination)).Plan);
        Assert.Empty(result.Files);
        Assert.Equal(old,Assert.Single((await BaselineBackupTests.Read(destination)).Mappings));
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(destination,"file.txt")));
    }

    [Theory]
    [InlineData("wal")]
    [InlineData("busy")]
    [InlineData("schema")]
    public async Task UnsafePreviewCatalog_BlocksWithoutWriting(string fault)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        BackupStoreSession? held=null;
        try
        {
            var store=Path.Combine(destination,".smartbackup");
            if(fault=="wal") await File.WriteAllTextAsync(Path.Combine(store,"catalog.db-wal"),"fixture unapplied WAL");
            if(fault=="schema") {using var raw=CatalogRecoveryTests.OpenRaw(store); CatalogRecoveryTests.Execute(raw,"UPDATE SchemaInfo SET Version=999;");}
            if(fault=="busy") held=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
            var before=BaselineBackupTests.Tree(destination,fault=="busy");
            var preview=await SafeCopyTests.Plan(source,destination);
            Assert.False(preview.Plan.IsExecutable);
            Assert.Equal(before,BaselineBackupTests.Tree(destination,fault=="busy"));
        }
        finally {if(held is not null) await held.DisposeAsync();}
    }

    private sealed class BaselineWriterIO(string baseline) : BackupFileIO
    {
        public bool Blocked {get;private set;}
        public override FileStream CreateStaging(string path)
        {
            try {using var writer=new FileStream(baseline,FileMode.Open,FileAccess.Write,FileShare.Read);}
            catch(IOException) {Blocked=true;}
            return base.CreateStaging(path);
        }
    }
    private sealed class MappingFaultIO(string root) : BackupFileIO
    {
        public override void MoveNoReplace(string source,string destination)
        {
            base.MoveNoReplace(source,destination);
            using var raw=CatalogRecoveryTests.OpenRaw(Path.Combine(root,".smartbackup"));
            CatalogRecoveryTests.Execute(raw,"CREATE TRIGGER FixtureP6MappingFault BEFORE INSERT ON SourceMappings BEGIN SELECT RAISE(ABORT,'fixture P6 rollback'); END;");
        }
    }
}

