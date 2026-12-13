using System.Collections.Immutable;
using System.Text.Json;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Recovery;
using SmartBackupMove.Infrastructure.Restore;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class RestoreTests
{
    [Fact]
    public async Task FullRoundTrip_RecreatesEveryPathAndBytesIncludingSharedUnicodeAndEmptyFiles()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,manifest)=await Fixture(workspace);
        var expected=Tree(source); var before=BackupStoreTests.Capture(destination);
        var restore=Path.Combine(workspace.RootPath,"restored");
        var request=new RestoreRequest(manifest,restore);
        var preview=await new RestoreService().PreviewAsync(request,CancellationToken.None);
        Assert.True(preview.CanRestore,string.Join(";",preview.Errors)); Assert.Equal(4,preview.Files.Length);
        Assert.False(Directory.Exists(restore)); Assert.Equal(before,BackupStoreTests.Capture(destination));
        var result=await new RestoreService().RestoreAsync(request,null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error); Assert.True(result.AllSelectedFilesRestored);
        Assert.False(result.FromIncompleteJob); Assert.Equal(expected,Tree(restore));
        Assert.Equal(before,BackupStoreTests.Capture(destination)); Assert.Equal(expected,Tree(source));
        Assert.Equal(File.GetLastWriteTimeUtc(Path.Combine(source,"Tiếng Việt","bài.txt")),File.GetLastWriteTimeUtc(Path.Combine(restore,"Tiếng Việt","bài.txt")));
        Assert.True((File.GetAttributes(Path.Combine(restore,"Tiếng Việt","bài.txt"))&FileAttributes.Hidden)!=0);
    }

    [Theory]
    [InlineData("Tiếng Việt",2)]
    [InlineData("Tiếng Việt\\bài.txt",1)]
    public async Task Filter_RestoresOnlyChosenFileOrSubtree(string filter,int count)
    {
        using var workspace=new TemporaryWorkspace(); var (_,_,manifest)=await Fixture(workspace);
        var restore=Path.Combine(workspace.RootPath,"filtered");
        var result=await new RestoreService().RestoreAsync(new(manifest,restore,filter),null,CancellationToken.None);
        Assert.True(result.AllSelectedFilesRestored,result.Error); Assert.False(result.IsComplete);
        Assert.Equal(count,Tree(restore).Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MissingOrCorruptMappedContent_FailsAndNeverSubstitutesSameNamedFile(bool corrupt)
    {
        using var workspace=new TemporaryWorkspace(); var (_,destination,manifest)=await Fixture(workspace);
        var snapshot=await BaselineBackupTests.Read(destination);
        var mapping=snapshot.Mappings.Single(m=>m.SourceRelativePath=="Tiếng Việt\\bài.txt");
        var location=snapshot.Locations.Single(l=>l.LocationId==mapping.LocationId);
        var content=Path.Combine(destination,location.DestinationRelativePath);
        if(corrupt) await File.WriteAllTextAsync(content,"wrong bytes");
        else File.Move(content,Path.Combine(workspace.RootPath,"kept-content"),false);
        await PlanningServiceTests.Write(destination,"Tiếng Việt/bài.txt","wrong same name");
        var restore=Path.Combine(workspace.RootPath,"failed");
        var preview=await new RestoreService().PreviewAsync(new(manifest,restore),CancellationToken.None);
        Assert.Contains(preview.Files,f=>!f.ContentAvailable);
        var result=await new RestoreService().RestoreAsync(new(manifest,restore),null,CancellationToken.None);
        Assert.False(result.AllSelectedFilesRestored); Assert.False(result.IsComplete);
        Assert.Contains(result.Files,f=>f.SourceRelativePath=="Tiếng Việt\\bài.txt"&&f.State==RestoreFileState.Failed);
        Assert.False(File.Exists(Path.Combine(restore,"Tiếng Việt","bài.txt")));
    }

    [Theory]
    [InlineData("..\\..\\escape.txt")]
    [InlineData("C:\\escape.txt")]
    public async Task HostileManifest_IsRejectedBeforeCreatingRestoreRoot(string hostile)
    {
        using var workspace=new TemporaryWorkspace(); var (_,_,manifest)=await Fixture(workspace);
        var json=await File.ReadAllTextAsync(manifest);
        json=json.Replace(JsonSerializer.Serialize("Tiếng Việt\\bài.txt"),JsonSerializer.Serialize(hostile),StringComparison.Ordinal);
        var edited=Path.Combine(workspace.RootPath,"hostile.json"); await File.WriteAllTextAsync(edited,json);
        var restore=Path.Combine(workspace.RootPath,"blocked");
        var result=await new RestoreService().RestoreAsync(new(edited,restore),null,CancellationToken.None);
        Assert.False(result.IsComplete); Assert.NotNull(result.Error); Assert.False(Directory.Exists(restore));
    }

    [Theory]
    [InlineData("source")]
    [InlineData("destination")]
    [InlineData("nested")]
    [InlineData("nonempty")]
    public async Task UnsafeRestoreRoot_IsRejectedWithoutChanges(string kind)
    {
        using var workspace=new TemporaryWorkspace(); var (source,destination,manifest)=await Fixture(workspace);
        var restore=kind switch {"source"=>source,"destination"=>destination,"nested"=>Path.Combine(destination,"restore"),_=>WindowsFixture.CreateRoot(workspace,"occupied")};
        if(kind=="nonempty") await PlanningServiceTests.Write(restore,"keep.txt","keep");
        var before=BackupStoreTests.Capture(workspace.RootPath);
        var result=await new RestoreService().RestoreAsync(new(manifest,restore),null,CancellationToken.None);
        Assert.False(result.IsComplete); Assert.NotNull(result.Error); Assert.Equal(before,BackupStoreTests.Capture(workspace.RootPath));
    }

    [Fact]
    public async Task ReadOnlyStore_WithWriterLockAndNoCatalogAccess_StillRestoresFromManifest()
    {
        using var workspace=new TemporaryWorkspace(); var (_,destination,manifest)=await Fixture(workspace);
        var before=BackupStoreTests.Capture(destination);
        RestoreResult result;
        await using(var writer=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None))
            result=await new RestoreService().RestoreAsync(new(manifest,Path.Combine(workspace.RootPath,"read-only")),null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error); Assert.Equal(before,BackupStoreTests.Capture(destination));
    }

    [Fact]
    public async Task CrashWal_RestoreDoesNotCheckpointOrChangeStore()
    {
        using var workspace=new TemporaryWorkspace(); var (source,destination,manifest)=await Fixture(workspace);
        await RecoveryInspectionTests.Crash(workspace,source,destination,"wal","");
        var before=BackupStoreTests.Capture(destination);
        var restore=Path.Combine(workspace.RootPath,"wal-restored");
        var preview=await new RestoreService().PreviewAsync(new(manifest,restore),CancellationToken.None);
        Assert.True(preview.CanRestore,string.Join(";",preview.Errors)); Assert.True(preview.CatalogNeedsReconciliation);
        var result=await new RestoreService().RestoreAsync(new(manifest,restore),null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error); Assert.Contains(result.Warnings,w=>w.Contains("đối soát",StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Tree(source),Tree(restore)); Assert.Equal(before,BackupStoreTests.Capture(destination));
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public async Task CrashPartialRoundTrip_RestoresOnlyCommittedAndListsMissingPaths(bool legacy,bool wal)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await PlanningServiceTests.Write(source,"second.txt","not committed");
        await RecoveryInspectionTests.Crash(workspace,source,destination,"backup","AfterMapping");
        var recovery=new RecoveryService(destination); var report=await recovery.ReconcileStoreAsync(CancellationToken.None);
        foreach(var op in report.Items.Where(i=>i.OperationId is not null && i.Actions.Contains(RecoveryAction.MarkOrphaned)))
            Assert.True((await recovery.ExecuteAsync(RecoveryAction.MarkOrphaned,op.JobId,op.OperationId,null,CancellationToken.None)).Succeeded);
        var job=Assert.Single(report.Items.Where(i=>i.Kind==RecoveryKind.IncompleteJob));
        var partial=await recovery.ExecuteAsync(RecoveryAction.FinalizePartialManifest,job.JobId,null,null,CancellationToken.None);
        Assert.True(partial.Succeeded,partial.Error);
        var manifest=partial.ManifestPath!;
        if(legacy)
        {
            var node=System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(manifest))!.AsObject(); node.Remove("OmittedSourceRelativePaths");
            manifest=Path.Combine(workspace.RootPath,"legacy-partial.json"); await File.WriteAllTextAsync(manifest,node.ToJsonString());
        }
        else File.Move(Path.Combine(destination,".smartbackup","catalog.db"),Path.Combine(workspace.RootPath,"catalog-kept.db"),false);
        if(wal) await RecoveryInspectionTests.Crash(workspace,source,destination,"wal","");
        var before=BackupStoreTests.Capture(destination); var restore=Path.Combine(workspace.RootPath,"partial-restored");
        var result=await new RestoreService().RestoreAsync(new(manifest,restore),null,CancellationToken.None);
        Assert.True(result.AllSelectedFilesRestored,result.Error); Assert.False(result.IsComplete); Assert.True(result.FromIncompleteJob);
        Assert.Contains("job chưa đầy đủ",result.ScopeMessage); Assert.True(result.OmittedPathsKnown); Assert.Contains("second.txt",result.OmittedSourcePaths);
        Assert.Equal(new[]{"file.txt:"+SafeCopyTests.Hash(Path.Combine(source,"file.txt"))},Tree(restore));
        Assert.Equal(before,BackupStoreTests.Capture(destination)); Assert.Equal("not committed",await File.ReadAllTextAsync(Path.Combine(source,"second.txt")));
    }

    internal static async Task<(string Source,string Destination,string Manifest)> Fixture(TemporaryWorkspace workspace)
    {
        var source=WindowsFixture.CreateRoot(workspace,"source"); var destination=WindowsFixture.CreateRoot(workspace,"destination");
        await PlanningServiceTests.Write(source,"Tiếng Việt/bài.txt","shared");
        await PlanningServiceTests.Write(source,"Tiếng Việt/khác.txt","shared");
        await PlanningServiceTests.Write(source,"else/third.txt","shared");
        await PlanningServiceTests.Write(source,"empty.txt","");
        var special=Path.Combine(source,"Tiếng Việt","bài.txt"); File.SetLastWriteTimeUtc(special,new DateTime(2026,1,2,3,4,5,DateTimeKind.Utc)); File.SetAttributes(special,File.GetAttributes(special)|FileAttributes.Hidden);
        await PlanningServiceTests.Write(destination,"rải rác/content.bin","shared");
        var result=await BaselineBackupTests.Run((await SafeCopyTests.Plan(source,destination)).Plan);
        return(source,destination,Path.Combine(destination,".smartbackup","manifests",result.JobId+".json"));
    }
    internal static string[] Tree(string root) => Directory.GetFiles(root,"*",SearchOption.AllDirectories)
        .Select(p=>Path.GetRelativePath(root,p)+":"+SafeCopyTests.Hash(p)).Order(StringComparer.Ordinal).ToArray();
}
