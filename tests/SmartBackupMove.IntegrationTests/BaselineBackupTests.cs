using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class BaselineBackupTests
{
    [Fact]
    public async Task ChangedSource_CreatesLinkedVersionAndOldManifestStillResolves()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var first=await Run(plan);
        var firstMapping=Assert.Single((await Read(destination)).Mappings);
        await File.WriteAllTextAsync(Path.Combine(source,"file.txt"),"new content");
        var second=await Run((await SafeCopyTests.Plan(source,destination)).Plan);
        var snapshot=await Read(destination);
        var next=Assert.Single(snapshot.Mappings.Where(m=>m.JobId==second.JobId));
        Assert.Equal(firstMapping.MappingId,next.PreviousMappingId);
        Assert.Equal(firstMapping,snapshot.Mappings.Single(m=>m.MappingId==firstMapping.MappingId));
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(destination,"file.txt")));
        Assert.Equal("new content",await File.ReadAllTextAsync(Path.Combine(destination,second.Files[0].TargetRelativePath!)));
        await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var manifest=await new ManifestStore(session).ReadAsync(first.JobId,CancellationToken.None);
        Assert.Equal("file.txt",Assert.Single(manifest.Mappings).DestinationRelativePath);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExternalEdit_IsConflictEvenWhenSourceNewer(bool changeSource)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await Run(plan);
        var path=Path.Combine(destination,"file.txt"); var time=File.GetLastWriteTimeUtc(path);
        await File.WriteAllTextAsync(path,"xyz"); File.SetLastWriteTimeUtc(path,time);
        if(changeSource) await File.WriteAllTextAsync(Path.Combine(source,"file.txt"),"newer source");
        File.SetLastWriteTimeUtc(Path.Combine(source,"file.txt"),DateTime.UtcNow.AddHours(1));
        var before=Tree(destination);
        var next=(await SafeCopyTests.Plan(source,destination)).Plan;
        Assert.Equal(ActionKind.Conflict,Assert.Single(next.Actions).Kind);
        Assert.False(next.IsExecutable);
        Assert.Contains("Đích đã bị sửa bên ngoài",next.Actions[0].Reason);
        Assert.Equal(before,Tree(destination));
        Assert.Equal("xyz",await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task ThreeUnchangedRuns_LinkMappingsWithoutAdditionalContent()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var first=await Run(plan);
        var second=await Run((await SafeCopyTests.Plan(source,destination)).Plan);
        var third=await Run((await SafeCopyTests.Plan(source,destination)).Plan);
        Assert.False(Assert.Single(second.Files).CreatedNewFile);
        Assert.False(Assert.Single(third.Files).CreatedNewFile);
        var snapshot=await Read(destination);
        Assert.Single(snapshot.Locations); Assert.Equal(3,snapshot.Mappings.Length);
        var a=snapshot.Mappings.Single(m=>m.JobId==first.JobId);
        var b=snapshot.Mappings.Single(m=>m.JobId==second.JobId);
        var c=snapshot.Mappings.Single(m=>m.JobId==third.JobId);
        Assert.Equal(a.MappingId,b.PreviousMappingId); Assert.Equal(b.MappingId,c.PreviousMappingId);
    }

    [Fact]
    public async Task DifferentSourceRootsWithSamePath_HaveSeparateHistory()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var other=WindowsFixture.CreateRoot(workspace,"other-source");
        await File.WriteAllTextAsync(Path.Combine(other,"file.txt"),"second root");
        await Run(plan); var second=await Run((await SafeCopyTests.Plan(other,destination)).Plan);
        var secondMap=(await Read(destination)).Mappings.Single(m=>m.JobId==second.JobId);
        Assert.Null(secondMap.PreviousMappingId);
        await File.WriteAllTextAsync(Path.Combine(source,"file.txt"),"first root changed");
        var third=await Run((await SafeCopyTests.Plan(source,destination)).Plan);
        var snapshot=await Read(destination);
        var next=snapshot.Mappings.Single(m=>m.JobId==third.JobId);
        var previous=snapshot.Mappings.Single(m=>m.MappingId==next.PreviousMappingId);
        Assert.Equal(next.SourceRootId,previous.SourceRootId);
        Assert.NotEqual(secondMap.SourceRootId,next.SourceRootId);
    }

    [Fact]
    public async Task ClockRollback_DoesNotSelectAnOlderBaseline()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await Run(plan);
        using(var raw=CatalogRecoveryTests.OpenRaw(Path.Combine(destination,".smartbackup")))
            CatalogRecoveryTests.Execute(raw,"UPDATE Jobs SET CreatedUtc='2099-01-01T00:00:00.0000000+00:00';");
        var second=await Run((await SafeCopyTests.Plan(source,destination)).Plan);
        var third=await Run((await SafeCopyTests.Plan(source,destination)).Plan);
        var snapshot=await Read(destination);
        Assert.Equal(snapshot.Mappings.Single(m=>m.JobId==second.JobId).MappingId,
            snapshot.Mappings.Single(m=>m.JobId==third.JobId).PreviousMappingId);
    }

    [Fact]
    public async Task RemovedAndRenamedSource_KeepsOldMappingsAndReusesContent()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await Run(plan);
        var old=Assert.Single((await Read(destination)).Mappings);
        File.Move(Path.Combine(source,"file.txt"),Path.Combine(source,"renamed.txt"),false);
        var second=await Run((await SafeCopyTests.Plan(source,destination)).Plan);
        Assert.False(Assert.Single(second.Files).CreatedNewFile);
        var snapshot=await Read(destination);
        Assert.Contains(old,snapshot.Mappings); Assert.Single(snapshot.Locations);
        Assert.Null(snapshot.Mappings.Single(m=>m.JobId==second.JobId).PreviousMappingId);
    }

    internal static async Task<BackupExecutionResult> Run(BackupPlan plan)
    { var result=await new BackupExecutor().ExecuteAsync(plan,null,CancellationToken.None); Assert.True(result.IsComplete,result.Error); return result; }
    internal static async Task<CatalogSnapshot> Read(string destination)
    {
        await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        return await (await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None)).ReadAsync(CancellationToken.None);
    }
    internal static string[] Tree(string root,bool omitWriterLock=false)=>Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
        .Where(p=>!omitWriterLock || Path.GetFileName(p)!="writer.lock")
        .Order(StringComparer.Ordinal).Select(p=>Path.GetRelativePath(root,p)+":"+SafeCopyTests.Hash(p)).ToArray();
}
