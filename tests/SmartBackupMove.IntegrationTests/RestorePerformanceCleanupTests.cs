using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Restore;

namespace SmartBackupMove.IntegrationTests;

public class RestorePerformanceCleanupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedOrCancelledRestore_ReportsOwnedStaging_AndDeletesOnlyExplicitSelection(bool cancel)
    {
        using var workspace=new TemporaryWorkspace();var (source,destination,manifest)=await RestoreTests.Fixture(workspace);
        var sourceBefore=RestoreTests.Tree(source);var storeBefore=BackupStoreTests.Capture(destination);
        using var cts=new CancellationTokenSource();var service=new RestoreService(new StopIO(cancel,cts));
        var result=await service.RestoreAsync(new(manifest,Path.Combine(workspace.RootPath,"restore"),"Tiếng Việt\\bài.txt"),null,cts.Token);
        var staging=Assert.Single(result.PendingStaging);Assert.True(File.Exists(staging.Path));
        var cleanup=Assert.Single(await service.CleanupStagingAsync([staging],CancellationToken.None));
        Assert.True(cleanup.Deleted,cleanup.Error);Assert.False(File.Exists(staging.Path));
        Assert.Equal(sourceBefore,RestoreTests.Tree(source));Assert.Equal(storeBefore,BackupStoreTests.Capture(destination));
    }

    [Fact]
    public async Task Cleanup_RejectsForgedProofAndReplacementIdentity_PreservesSource()
    {
        using var workspace=new TemporaryWorkspace();var (source,_,manifest)=await RestoreTests.Fixture(workspace);
        var sourceBefore=RestoreTests.Tree(source);using var cts=new CancellationTokenSource();
        var service=new RestoreService(new StopIO(false,cts));
        var result=await service.RestoreAsync(new(manifest,Path.Combine(workspace.RootPath,"restore"),"Tiếng Việt\\bài.txt"),null,CancellationToken.None);
        var staging=Assert.Single(result.PendingStaging);
        var forged=staging with {Path=Path.Combine(source,"Tiếng Việt","bài.txt")};
        Assert.False(Assert.Single(await service.CleanupStagingAsync([forged],CancellationToken.None)).Deleted);
        Assert.False(Assert.Single(await service.CleanupStagingAsync([staging with {}],CancellationToken.None)).Deleted);
        Assert.True(File.Exists(staging.Path));
        Assert.False(Assert.Single(await new RestoreService().CleanupStagingAsync([staging],CancellationToken.None)).Deleted);
        File.Move(staging.Path,staging.Path+".kept",false);await File.WriteAllTextAsync(staging.Path,"replacement");
        Assert.False(Assert.Single(await service.CleanupStagingAsync([staging],CancellationToken.None)).Deleted);
        Assert.Equal("replacement",await File.ReadAllTextAsync(staging.Path));Assert.Equal(sourceBefore,RestoreTests.Tree(source));
    }

    [Fact]
    public async Task Cleanup_RejectsReplacedRoot_AndCancellationKeepsStaging()
    {
        using var workspace=new TemporaryWorkspace();var (_,_,manifest)=await RestoreTests.Fixture(workspace);
        using var cts=new CancellationTokenSource();var service=new RestoreService(new StopIO(false,cts));
        var root=Path.Combine(workspace.RootPath,"restore");
        var result=await service.RestoreAsync(new(manifest,root,"Tiếng Việt\\bài.txt"),null,CancellationToken.None);
        var staging=Assert.Single(result.PendingStaging);
        cts.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>service.CleanupStagingAsync([staging],cts.Token));
        Assert.True(File.Exists(staging.Path));
        Directory.Move(root,root+"-kept");Directory.CreateDirectory(root);
        File.Move(Path.Combine(root+"-kept",Path.GetFileName(staging.Path)),staging.Path,false);
        Assert.False(Assert.Single(await service.CleanupStagingAsync([staging],CancellationToken.None)).Deleted);
        Assert.True(File.Exists(staging.Path));
    }

    [Fact]
    public async Task Restore_ReadsStoreOnlyForCopyAndSingleVerificationPass()
    {
        using var workspace=new TemporaryWorkspace();var (_,_,manifest)=await RestoreTests.Fixture(workspace);
        var io=new CountIO();var result=await new RestoreService(io).RestoreAsync(new(manifest,Path.Combine(workspace.RootPath,"restore"),"Tiếng Việt\\bài.txt"),null,CancellationToken.None);
        Assert.True(result.AllSelectedFilesRestored,result.Error);Assert.Empty(result.PendingStaging);
        Assert.Equal(1,io.Rewinds);
    }

    private sealed class StopIO(bool cancel,CancellationTokenSource cts):BackupFileIO
    {
        public override void Checkpoint(string point,Guid operationId)
        {if(point=="RestoreDuringCopy") {if(cancel) cts.Cancel();else throw new IOException("fixture fault");}}
    }
    private sealed class CountIO:BackupFileIO
    {
        internal int Rewinds;
        public override Stream OpenRead(Microsoft.Win32.SafeHandles.SafeFileHandle handle,string path)=>new CountStream(base.OpenRead(handle,path),this);
    }
    private sealed class CountStream(Stream inner,CountIO owner):Stream
    {
        public override bool CanRead=>inner.CanRead;public override bool CanSeek=>inner.CanSeek;public override bool CanWrite=>false;
        public override long Length=>inner.Length;public override long Position {get=>inner.Position;set {owner.Rewinds++;inner.Position=value;}}
        public override int Read(byte[] buffer,int offset,int count)=>inner.Read(buffer,offset,count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)=>inner.ReadAsync(buffer,ct);
        public override long Seek(long offset,SeekOrigin origin)=>inner.Seek(offset,origin);
        public override void Flush()=>inner.Flush();public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        protected override void Dispose(bool disposing) {if(disposing) inner.Dispose();base.Dispose(disposing);}
    }
}
