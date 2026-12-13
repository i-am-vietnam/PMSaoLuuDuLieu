using System.Collections.Immutable;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Planning;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class SafeCopyTests
{
    [Fact]
    public async Task NewFile_CompletesDurableManifestAndMapping_WithoutChangingSource()
    {
        using var workspace = new TemporaryWorkspace();
        var (source,destination,plan) = await Fixture(workspace);
        var before = Hash(Path.Combine(source,"file.txt"));
        var result = await new BackupExecutor().ExecuteAsync(plan,null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error);
        Assert.True(result.ManifestDurable);
        Assert.Equal(OperationState.MappingCommitted,Assert.Single(result.Files).State);
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(destination,"file.txt")));
        Assert.Equal(before,Hash(Path.Combine(source,"file.txt")));
        await using var session = await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var catalog = await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None);
        var read = await catalog.ReadAsync(CancellationToken.None);
        Assert.Single(read.Mappings);
        Assert.Equal(OperationState.BackupVerified,Assert.Single(read.Jobs).Status);
        var manifest = await new ManifestStore(session).ReadAsync(result.JobId,CancellationToken.None);
        Assert.Equal("file.txt",Assert.Single(manifest.Mappings).SourceRelativePath);
        using var raw = CatalogRecoveryTests.OpenRaw(session.StorePath);
        Assert.Equal(1L,CatalogRecoveryTests.Scalar(raw,"SELECT ManifestDurable FROM Jobs;"));
    }

    [Fact]
    public async Task ExistingDifferentContent_OriginalBytesRemainAndNewVersionIsSeparate()
    {
        using var workspace = new TemporaryWorkspace();
        var (source,destination,_) = await Fixture(workspace);
        await File.WriteAllTextAsync(Path.Combine(destination,"file.txt"),"old");
        var plan = (await Plan(source,destination)).Plan;
        var result = await new BackupExecutor().ExecuteAsync(plan,null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error);
        var file = Assert.Single(result.Files);
        Assert.NotEqual("file.txt",file.TargetRelativePath);
        Assert.Equal("old",await File.ReadAllTextAsync(Path.Combine(destination,"file.txt")));
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(destination,file.TargetRelativePath!)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SourceChangedAfterPlan_RequiresRescanAndNeverCommits(bool preserveMetadata)
    {
        using var workspace = new TemporaryWorkspace();
        var (source,destination,plan) = await Fixture(workspace);
        var path = Path.Combine(source,"file.txt");
        var time = File.GetLastWriteTimeUtc(path);
        await File.WriteAllTextAsync(path,preserveMetadata ? "xyz" : "changed bytes");
        if (preserveMetadata) File.SetLastWriteTimeUtc(path,time);
        var result = await new BackupExecutor().ExecuteAsync(plan,null,CancellationToken.None);
        Assert.Equal(OperationState.NeedsRescan,Assert.Single(result.Files).State);
        Assert.False(result.IsComplete);
        Assert.False(File.Exists(Path.Combine(destination,"file.txt")));
        await AssertNoMappings(destination);
    }

    [Fact]
    public async Task SourceOpenForWriting_IsBusyOrChangedAndIsKept()
    {
        using var workspace = new TemporaryWorkspace();
        var (source,destination,plan) = await Fixture(workspace);
        await using var writer = new FileStream(Path.Combine(source,"file.txt"),FileMode.Open,FileAccess.ReadWrite,FileShare.Read);
        var result = await new BackupExecutor().ExecuteAsync(plan,null,CancellationToken.None);
        Assert.Contains("BusyOrChanged",Assert.Single(result.Files).Error);
        Assert.False(File.Exists(Path.Combine(destination,"file.txt")));
        await AssertNoMappings(destination);
    }

    [Theory]
    [InlineData("read")]
    [InlineData("write")]
    [InlineData("corrupt")]
    [InlineData("space")]
    [InlineData("fat32")]
    public async Task InjectedCopyFault_NeverCommitsAndKeepsSource(string fault)
    {
        using var workspace = new TemporaryWorkspace();
        var (source,destination,plan) = await Fixture(workspace);
        var before = Hash(Path.Combine(source,"file.txt"));
        if (fault == "fat32")
            plan = plan with {Actions=[plan.Actions[0] with {Source=plan.Actions[0].Source with {Length=(long)uint.MaxValue+1,ContentKey=new((long)uint.MaxValue+1,new string('a',64))}}]};
        var result = await new BackupExecutor(new FaultIO(source,fault)).ExecuteAsync(plan,null,CancellationToken.None);
        Assert.False(result.IsComplete);
        Assert.NotEqual(OperationState.MappingCommitted,Assert.Single(result.Files).State);
        if(fault is "space" or "fat32") Assert.DoesNotContain("BusyOrChanged",result.Files[0].Error);
        Assert.False(File.Exists(Path.Combine(destination,"file.txt")));
        Assert.Equal(before,Hash(Path.Combine(source,"file.txt")));
        await AssertNoMappings(destination);
        if (fault is "write" or "corrupt")
            Assert.Single(Directory.EnumerateFiles(Path.Combine(destination,".smartbackup","staging"),"*.tmp"));
    }

    [Fact]
    public async Task OccupiedFinalName_RetriesVersionWithoutOverwritingWinner()
    {
        using var workspace = new TemporaryWorkspace();
        var (_,destination,plan) = await Fixture(workspace);
        var io = new OccupiedIO();
        var result = await new BackupExecutor(io).ExecuteAsync(plan,null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error);
        Assert.Equal("other writer",await File.ReadAllTextAsync(Path.Combine(destination,"file.txt")));
        Assert.NotEqual("file.txt",Assert.Single(result.Files).TargetRelativePath);
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(destination,result.Files[0].TargetRelativePath!)));
    }

    [Fact]
    public async Task CancellationDuringCopy_IsCancelledWithoutMapping()
    {
        using var workspace = new TemporaryWorkspace();
        var (source,destination,plan) = await Fixture(workspace);
        using var cancellation = new CancellationTokenSource();
        var result = await new BackupExecutor(new FaultIO(source,"cancel",cancellation)).ExecuteAsync(plan,null,cancellation.Token);
        Assert.Equal(OperationState.Cancelled,Assert.Single(result.Files).State);
        Assert.False(File.Exists(Path.Combine(destination,"file.txt")));
        await AssertNoMappings(destination);
    }

    [Fact]
    public async Task ReuseCandidateChangedAfterPlan_IsNeverTrusted()
    {
        using var workspace = new TemporaryWorkspace();
        var (source,destination,_) = await Fixture(workspace);
        var candidate = Path.Combine(destination,"saved.dat");
        await File.WriteAllTextAsync(candidate,"abc");
        var plan = (await Plan(source,destination)).Plan;
        Assert.Equal(ActionKind.ReuseExisting,Assert.Single(plan.Actions).Kind);
        var time = File.GetLastWriteTimeUtc(candidate);
        await File.WriteAllTextAsync(candidate,"xyz"); File.SetLastWriteTimeUtc(candidate,time);
        var result = await new BackupExecutor().ExecuteAsync(plan,null,CancellationToken.None);
        Assert.False(result.IsComplete);
        Assert.NotEqual(OperationState.MappingCommitted,Assert.Single(result.Files).State);
        Assert.Equal("xyz",await File.ReadAllTextAsync(candidate));
        await AssertNoMappings(destination);
    }

    [Fact]
    public async Task FailedPrimary_NeverAuthorizesDependentMapping()
    {
        using var workspace = new TemporaryWorkspace();
        var (source,destination,_) = await Fixture(workspace);
        await File.WriteAllTextAsync(Path.Combine(source,"same.txt"),"abc");
        var plan = (await Plan(source,destination)).Plan;
        Assert.Contains(plan.Actions,a => a.Kind == ActionKind.ReusePlanned);
        var result = await new BackupExecutor(new FaultIO(source,"write")).ExecuteAsync(plan,null,CancellationToken.None);
        Assert.Equal(2,result.Files.Length);
        Assert.All(result.Files,f => Assert.Equal(OperationState.Failed,f.State));
        Assert.Contains(result.Files,f => f.Error!.Contains("DependencyFailed",StringComparison.Ordinal));
        await AssertNoMappings(destination);
    }

    [Fact]
    public async Task SecondRunWithFreshPlan_CreatesZeroNewFilesAndKeepsAllMappings()
    {
        using var workspace = new TemporaryWorkspace();
        var (source,destination,_) = await Fixture(workspace);
        await File.WriteAllTextAsync(Path.Combine(source,"same.txt"),"abc");
        var executor = new BackupExecutor();
        var first = await executor.ExecuteAsync((await Plan(source,destination)).Plan,null,CancellationToken.None);
        Assert.True(first.IsComplete,first.Error);
        Assert.Single(first.Files,f => f.CreatedNewFile);
        var second = await executor.ExecuteAsync((await Plan(source,destination)).Plan,null,CancellationToken.None);
        Assert.True(second.IsComplete,second.Error);
        Assert.DoesNotContain(second.Files,f => f.CreatedNewFile);
        await using var session = await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var read = await (await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None)).ReadAsync(CancellationToken.None);
        Assert.Equal(4,read.Mappings.Length);
        Assert.Single(read.Locations);
    }

    [Fact]
    public async Task UnicodeAndPathLongerThan260Characters_AreBackedUp()
    {
        using var workspace = new TemporaryWorkspace();
        var source = WindowsFixture.CreateRoot(workspace,"source");
        var destination = WindowsFixture.CreateRoot(workspace,"destination");
        var relative = string.Join('\\',Enumerable.Repeat("Thư mục dữ liệu dài " + new string('x',35),5)) + @"\Bài tập.pdf";
        await PlanningServiceTests.Write(source,relative,"nội dung");
        Assert.True(Path.Combine(destination,relative).Length > 260);
        var result = await new BackupExecutor().ExecuteAsync((await Plan(source,destination)).Plan,null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error);
        Assert.Equal("nội dung",await File.ReadAllTextAsync(Path.Combine(destination,relative)));
    }

    internal static async Task<(string Source,string Destination,BackupPlan Plan)> Fixture(TemporaryWorkspace workspace)
    {
        var source = WindowsFixture.CreateRoot(workspace,"source"); var destination = WindowsFixture.CreateRoot(workspace,"destination");
        await PlanningServiceTests.Write(source,"file.txt","abc");
        return(source,destination,(await Plan(source,destination)).Plan);
    }
    internal static Task<PlanningResult> Plan(string source,string destination) => new PlanningService().BuildAsync(new(source,destination,BackupMode.Backup,[]),CancellationToken.None);
    internal static string Hash(string path) { using var input=File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(input)); }
    internal static async Task AssertNoMappings(string destination)
    {
        await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var read=await (await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None)).ReadAsync(CancellationToken.None);
        Assert.Empty(read.Mappings);
        using var raw=CatalogRecoveryTests.OpenRaw(session.StorePath);
        Assert.Equal(0L,CatalogRecoveryTests.Scalar(raw,"SELECT COALESCE(MAX(ManifestDurable),0) FROM Jobs;"));
    }

    internal sealed class OccupiedIO : BackupFileIO
    {
        private bool occupied;
        public override void MoveNoReplace(string source,string destination)
        { if (!occupied) {occupied=true; File.WriteAllText(destination,"other writer");} base.MoveNoReplace(source,destination); }
    }
    internal sealed class FaultIO(string sourceRoot,string fault,CancellationTokenSource? cancellation=null) : BackupFileIO
    {
        public override DestinationCapacity GetCapacity(string root) => fault == "space" ? new(0,"NTFS") : fault == "fat32" ? new(long.MaxValue,"FAT32") : base.GetCapacity(root);
        public override Stream OpenRead(SafeFileHandle handle,string path)
        {
            var stream=base.OpenRead(handle,path);
            return path.StartsWith(sourceRoot + "\\",StringComparison.OrdinalIgnoreCase) && fault is "read" or "cancel" ? new FaultReader(stream,fault,cancellation) : stream;
        }
        public override FileStream CreateStaging(string path) => fault is "write" or "corrupt" ? new FaultWriter(path,fault) : base.CreateStaging(path);
    }
    private sealed class FaultWriter(string path,string fault) : FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None,4096,FileOptions.Asynchronous)
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,CancellationToken cancellationToken=default)
        {
            if(fault=="write") throw new IOException("fixture write fault");
            var copy=buffer.ToArray(); if(copy.Length>0) copy[0]^=1;
            return base.WriteAsync(copy,cancellationToken);
        }
    }
    private sealed class FaultReader(Stream inner,string fault,CancellationTokenSource? cancellation) : Stream
    {
        public override bool CanRead=>true; public override bool CanSeek=>inner.CanSeek; public override bool CanWrite=>false;
        public override long Length=>inner.Length; public override long Position {get=>inner.Position;set=>inner.Position=value;}
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)
        {
            if(fault=="read") throw new IOException("fixture read fault");
            var count=await inner.ReadAsync(buffer,ct); cancellation!.Cancel(); return count;
        }
        public override int Read(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        public override long Seek(long offset,SeekOrigin origin)=>inner.Seek(offset,origin);
        public override void Flush()=>throw new NotSupportedException(); public override void SetLength(long value)=>throw new NotSupportedException();
        public override void Write(byte[] buffer,int offset,int count)=>throw new NotSupportedException();
        protected override void Dispose(bool disposing) {if(disposing) inner.Dispose(); base.Dispose(disposing);}
        public override async ValueTask DisposeAsync() {await inner.DisposeAsync(); GC.SuppressFinalize(this);}
    }
}
