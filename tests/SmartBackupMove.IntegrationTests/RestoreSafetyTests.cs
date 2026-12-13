using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Restore;

namespace SmartBackupMove.IntegrationTests;

public class RestoreSafetyTests
{
    [Fact]
    public async Task PendingJobWithoutWal_WarnsButRestoresOlderFullManifestReadOnly()
    {
        using var workspace=new TemporaryWorkspace();var (source,destination,manifest)=await RestoreTests.Fixture(workspace);
        await PlanningServiceTests.Write(source,"new.txt","new content");
        var failed=await new BackupExecutor(new FailIntentIO()).ExecuteAsync((await SafeCopyTests.Plan(source,destination)).Plan,null,CancellationToken.None);
        Assert.False(failed.IsComplete);
        var wal=Path.Combine(destination,".smartbackup","catalog.db-wal");Assert.True(!File.Exists(wal)||new FileInfo(wal).Length==0);
        var before=BackupStoreTests.Capture(destination);var restore=Path.Combine(workspace.RootPath,"restore");
        var preview=await new RestoreService().PreviewAsync(new(manifest,restore),CancellationToken.None);
        Assert.True(preview.CanRestore,string.Join(";",preview.Errors));Assert.True(preview.CatalogNeedsReconciliation);
        var result=await new RestoreService().RestoreAsync(new(manifest,restore),null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error);Assert.Contains(result.Warnings,w=>w.Contains("đối soát",StringComparison.OrdinalIgnoreCase));
        Assert.Equal(4,RestoreTests.Tree(restore).Length);Assert.Equal(before,BackupStoreTests.Capture(destination));
    }
    [Fact]
    public async Task InsufficientRestoreSpace_IsReportedBeforeStagingCreation()
    {
        using var workspace=new TemporaryWorkspace(); var (_,destination,manifest)=await RestoreTests.Fixture(workspace);
        var restore=Path.Combine(workspace.RootPath,"restore");var before=BackupStoreTests.Capture(destination);
        var result=await new RestoreService(new NoSpaceIO()).RestoreAsync(new(manifest,restore,"Tiếng Việt\\bài.txt"),null,CancellationToken.None);
        Assert.False(result.AllSelectedFilesRestored);Assert.Contains("InsufficientSpace",Assert.Single(result.Files).Error);
        Assert.Empty(Directory.GetFiles(restore,"*",SearchOption.AllDirectories));Assert.Equal(before,BackupStoreTests.Capture(destination));
    }
    [Theory]
    [InlineData("..\\escape.txt")]
    [InlineData("Tiếng Việt\\bài.txt")]
    public async Task PartialOmittedPaths_AreValidatedAsUntrustedInput(string omitted)
    {
        using var workspace=new TemporaryWorkspace(); var (_,destination,manifest)=await RestoreTests.Fixture(workspace);
        var json=Partial(await File.ReadAllTextAsync(manifest));
        json["OmittedSourceRelativePaths"]=System.Text.Json.JsonSerializer.SerializeToNode(new[]{omitted});
        var copied=Path.Combine(workspace.RootPath,"bad-partial.json"); await File.WriteAllTextAsync(copied,json.ToJsonString());
        var root=Path.Combine(workspace.RootPath,"restore"); var before=BackupStoreTests.Capture(destination);
        var result=await new RestoreService().RestoreAsync(new(copied,root),null,CancellationToken.None);
        Assert.False(result.IsComplete);Assert.NotNull(result.Error);Assert.False(Directory.Exists(root));
        Assert.Equal(before,BackupStoreTests.Capture(destination));
    }

    [Fact]
    public async Task LegacyPartialWithoutCatalog_ReportsUnknownOmissionsAndNeverClaimsFullRestore()
    {
        using var workspace=new TemporaryWorkspace(); var (_,destination,manifest)=await RestoreTests.Fixture(workspace);
        var json=Partial(await File.ReadAllTextAsync(manifest));
        var copied=Path.Combine(workspace.RootPath,"legacy-partial.json"); await File.WriteAllTextAsync(copied,json.ToJsonString());
        File.Move(Path.Combine(destination,".smartbackup","catalog.db"),Path.Combine(workspace.RootPath,"kept.db"),false);
        var before=BackupStoreTests.Capture(destination);
        var result=await new RestoreService().RestoreAsync(new(copied,Path.Combine(workspace.RootPath,"restore")),null,CancellationToken.None);
        Assert.True(result.AllSelectedFilesRestored,result.Error);Assert.True(result.FromIncompleteJob);Assert.False(result.IsComplete);
        Assert.False(result.OmittedPathsKnown);Assert.Contains(result.Warnings,w=>w.Contains("danh sách chưa xác định",StringComparison.Ordinal));
        Assert.Equal(before,BackupStoreTests.Capture(destination));
    }

    private static System.Text.Json.Nodes.JsonObject Partial(string content)
    {
        var json=System.Text.Json.Nodes.JsonNode.Parse(content)!.AsObject();
        json["SchemaVersion"]=2;json["IsPartial"]=true;json["PublicationId"]=Guid.NewGuid();json["ScanComplete"]=false;
        json["Errors"]=System.Text.Json.JsonSerializer.SerializeToNode(new[]{"Job chưa đầy đủ"});return json;
    }
    [Fact]
    public async Task SourceRenamedIntoRestoreSubdirectory_IsNotUsedAsOutputParent()
    {
        using var workspace=new TemporaryWorkspace(); var (source,_,manifest)=await RestoreTests.Fixture(workspace);
        var expected=RestoreTests.Tree(source); var restore=Path.Combine(workspace.RootPath,"restore");
        var moved=Path.Combine(restore,"Tiếng Việt"); var io=new RenameSourceIO(source,moved);
        var result=await new RestoreService(io).RestoreAsync(new(manifest,restore,"Tiếng Việt\\bài.txt"),null,CancellationToken.None);
        Assert.True(io.Renamed); Assert.False(result.AllSelectedFilesRestored);
        Assert.Equal(RestoreFileState.Failed,Assert.Single(result.Files).State);
        Assert.Equal(expected,RestoreTests.Tree(moved));
    }
    [Fact]
    public async Task ForwardSlashManifestPaths_AreFilteredWithWindowsPathSemantics()
    {
        using var workspace=new TemporaryWorkspace(); var (_,_,manifest)=await RestoreTests.Fixture(workspace);
        var json=System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(manifest))!.AsObject();
        foreach(var mapping in json["Mappings"]!.AsArray())
        {
            mapping!["SourceRelativePath"]=mapping["SourceRelativePath"]!.GetValue<string>().Replace('\\','/');
            mapping["DestinationRelativePath"]=mapping["DestinationRelativePath"]!.GetValue<string>().Replace('\\','/');
        }
        var copied=Path.Combine(workspace.RootPath,"slash-manifest.json"); await File.WriteAllTextAsync(copied,json.ToJsonString());
        var root=Path.Combine(workspace.RootPath,"restore");
        var result=await new RestoreService().RestoreAsync(new(copied,root,"Tiếng Việt"),null,CancellationToken.None);
        Assert.True(result.AllSelectedFilesRestored,result.Error); Assert.Equal(2,RestoreTests.Tree(root).Length);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NewRootReplacedBeforeLease_IsRecheckedBeforeAnyFileWrite(bool replaceWithSource)
    {
        using var workspace=new TemporaryWorkspace(); var (source,destination,manifest)=await RestoreTests.Fixture(workspace);
        var replacement=replaceWithSource ? source : WindowsFixture.CreateRoot(workspace,"occupied-replacement");
        if(!replaceWithSource) await PlanningServiceTests.Write(replacement,"keep.txt","keep");
        var expected=RestoreTests.Tree(replacement); var restore=Path.Combine(workspace.RootPath,"restore");
        var io=new ReplaceRootIO(restore,replacement,Path.Combine(workspace.RootPath,"created-kept"));
        var result=await new RestoreService(io).RestoreAsync(new(manifest,restore),null,CancellationToken.None);
        Assert.True(io.Replaced); Assert.False(result.IsComplete); Assert.NotNull(result.Error);
        Assert.Equal(expected,RestoreTests.Tree(restore));
    }
    [Fact]
    public async Task PreviewOccupiedRoot_ListsConflictingPathsAndBlocksExecution()
    {
        using var workspace=new TemporaryWorkspace(); var (_,_,manifest)=await RestoreTests.Fixture(workspace);
        var restore=WindowsFixture.CreateRoot(workspace,"occupied");
        await PlanningServiceTests.Write(restore,"Tiếng Việt/bài.txt","winner");
        var before=BackupStoreTests.Capture(restore);
        var preview=await new RestoreService().PreviewAsync(new(manifest,restore),CancellationToken.None);
        Assert.False(preview.CanRestore); Assert.Equal(4,preview.Files.Length); Assert.True(preview.TotalBytes>0);
        Assert.Contains(preview.Files,f=>f.SourceRelativePath=="Tiếng Việt\\bài.txt"&&f.TargetExists);
        Assert.Equal(before,BackupStoreTests.Capture(restore));
    }

    [Fact]
    public async Task MissingCatalogAndOriginalSource_StillRestoresAndWarnsAboutReconciliation()
    {
        using var workspace=new TemporaryWorkspace(); var (source,destination,manifest)=await RestoreTests.Fixture(workspace);
        var expected=RestoreTests.Tree(source);
        Directory.Move(source,Path.Combine(workspace.RootPath,"source-kept"));
        File.Move(Path.Combine(destination,".smartbackup","catalog.db"),Path.Combine(workspace.RootPath,"catalog-kept.db"),false);
        var before=BackupStoreTests.Capture(destination); var restore=Path.Combine(workspace.RootPath,"restored");
        var preview=await new RestoreService().PreviewAsync(new(manifest,restore),CancellationToken.None);
        Assert.True(preview.CanRestore,string.Join(";",preview.Errors)); Assert.True(preview.CatalogNeedsReconciliation);
        var result=await new RestoreService().RestoreAsync(new(manifest,restore),null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error); Assert.Contains(result.Warnings,w=>w.Contains("đối soát",StringComparison.OrdinalIgnoreCase));
        Assert.Equal(expected,RestoreTests.Tree(restore)); Assert.Equal(before,BackupStoreTests.Capture(destination));
    }

    [JunctionFact]
    public async Task JunctionRestoreRoot_IsRejectedWithoutWritingTarget()
    {
        using var workspace=new TemporaryWorkspace(); var (_,_,manifest)=await RestoreTests.Fixture(workspace);
        var outside=WindowsFixture.CreateRoot(workspace,"outside"); var link=Path.Combine(workspace.RootPath,"link");
        WindowsFixture.CreateJunction(link,outside);
        try
        {
            var result=await new RestoreService().RestoreAsync(new(manifest,link),null,CancellationToken.None);
            Assert.False(result.IsComplete); Assert.NotNull(result.Error); Assert.Empty(Directory.GetFileSystemEntries(outside));
        }
        finally {WindowsFixture.RemoveJunction(workspace,link);}
    }

    [JunctionFact]
    public async Task JunctionInsertedDuringCopy_NeverWritesOutsideRestoreRoot()
    {
        using var workspace=new TemporaryWorkspace(); var (_,destination,manifest)=await RestoreTests.Fixture(workspace);
        var restore=Path.Combine(workspace.RootPath,"restore"); var outside=WindowsFixture.CreateRoot(workspace,"outside");
        var link=Path.Combine(restore,"Tiếng Việt"); var io=new JunctionIO(link,outside);
        var before=BackupStoreTests.Capture(destination);
        try
        {
            var result=await new RestoreService(io).RestoreAsync(new(manifest,restore,"Tiếng Việt"),null,CancellationToken.None);
            Assert.True(io.Inserted); Assert.False(result.AllSelectedFilesRestored);
            Assert.Empty(Directory.GetFileSystemEntries(outside)); Assert.Equal(before,BackupStoreTests.Capture(destination));
        }
        finally {if(new DirectoryInfo(link).LinkTarget is not null) WindowsFixture.RemoveJunction(workspace,link);}
    }

    [Fact]
    public async Task FinalNameOccupiedDuringCommit_DoesNotOverwriteAndKeepsStaging()
    {
        using var workspace=new TemporaryWorkspace(); var (_,destination,manifest)=await RestoreTests.Fixture(workspace);
        var restore=Path.Combine(workspace.RootPath,"restore"); var io=new OccupiedIO(); var before=BackupStoreTests.Capture(destination);
        var result=await new RestoreService(io).RestoreAsync(new(manifest,restore,"Tiếng Việt\\bài.txt"),null,CancellationToken.None);
        Assert.False(result.AllSelectedFilesRestored); Assert.Equal(RestoreFileState.Failed,Assert.Single(result.Files).State);
        Assert.Equal("winner",await File.ReadAllTextAsync(io.Final!)); Assert.Single(Directory.GetFiles(restore,"*.restore.tmp"));
        Assert.Equal(before,BackupStoreTests.Capture(destination));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelOrUnexpectedFault_NeverReportsSuccessOrChangesStore(bool fault)
    {
        using var workspace=new TemporaryWorkspace(); var (_,destination,manifest)=await RestoreTests.Fixture(workspace);
        using var cts=new CancellationTokenSource(); var before=BackupStoreTests.Capture(destination);
        var restore=Path.Combine(workspace.RootPath,"restore");
        var result=await new RestoreService(new StopIO(fault,cts)).RestoreAsync(new(manifest,restore,"Tiếng Việt\\bài.txt"),null,cts.Token);
        Assert.False(result.AllSelectedFilesRestored); Assert.False(result.IsComplete); Assert.NotNull(result.Error);
        var file=Assert.Single(result.Files); Assert.Equal(fault ? RestoreFileState.Failed : RestoreFileState.Cancelled,file.State);
        if(fault) Assert.Contains("ObjectDisposedException",file.Error);
        Assert.False(File.Exists(Path.Combine(restore,"Tiếng Việt","bài.txt"))); Assert.Single(Directory.GetFiles(restore,"*.restore.tmp"));
        Assert.Equal(before,BackupStoreTests.Capture(destination));
    }

    [Fact]
    public async Task WrongRequestedJob_IsRejectedBeforeRestoreDirectoryCreation()
    {
        using var workspace=new TemporaryWorkspace(); var (_,_,manifest)=await RestoreTests.Fixture(workspace);
        var restore=Path.Combine(workspace.RootPath,"restore");
        var result=await new RestoreService().RestoreAsync(new(manifest,restore,JobId:Guid.NewGuid()),null,CancellationToken.None);
        Assert.False(result.IsComplete); Assert.Contains("JobId",result.Error); Assert.False(Directory.Exists(restore));
    }

    private sealed class FailIntentIO : BackupFileIO
    {public override void Checkpoint(string point,Guid operationId) {if(point=="AfterCopyIntent") throw new IOException("fixture pending job");}}
    private sealed class NoSpaceIO : BackupFileIO
    {public override DestinationCapacity GetCapacity(string root)=>new(0,"NTFS");}
    private sealed class RenameSourceIO(string source,string target) : BackupFileIO
    {
        internal bool Renamed {get;private set;}
        public override void Checkpoint(string point,Guid operationId)
        {if(point=="RestoreDuringCopy"&&!Renamed) {Directory.Move(source,target);Renamed=true;}}
    }
    private sealed class ReplaceRootIO(string root,string replacement,string kept) : BackupFileIO
    {
        internal bool Replaced {get;private set;}
        public override void Checkpoint(string point,Guid operationId)
        {if(point=="RestoreRootCreated") {Directory.Move(root,kept);Directory.Move(replacement,root);Replaced=true;}}
    }
    private sealed class JunctionIO(string link,string target) : BackupFileIO
    {
        internal bool Inserted {get;private set;}
        public override void Checkpoint(string point,Guid operationId)
        {if(point=="RestoreDuringCopy"&&!Inserted) {WindowsFixture.CreateJunction(link,target); Inserted=true;}}
    }
    private sealed class OccupiedIO : BackupFileIO
    {
        internal string? Final {get;private set;}
        public override void MoveNoReplace(string source,string destination)
        {Final=destination; using(var output=new FileStream(destination,FileMode.CreateNew,FileAccess.Write)) output.Write("winner"u8); base.MoveNoReplace(source,destination);}
    }
    private sealed class StopIO(bool fault,CancellationTokenSource cts) : BackupFileIO
    {
        public override void Checkpoint(string point,Guid operationId)
        {if(point=="RestoreDuringCopy") {if(fault) throw new ObjectDisposedException("fixture restore fault"); cts.Cancel();}}
    }
}
