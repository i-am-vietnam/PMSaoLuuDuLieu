using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Abstractions;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Planning;
using SmartBackupMove.Infrastructure.Reporting;

namespace SmartBackupMove.IntegrationTests;
public class P10ReadEfficiencyTests
{
    [Fact]
    public async Task CompareAndHash_AcceptsDifferentShortReadBoundariesWithoutSeeking()
    {
        var bytes=Enumerable.Range(0,130001).Select(i=>(byte)i).ToArray();
        using var a=new ShortReadStream(bytes,137);using var b=new ShortReadStream(bytes,7919);
        var key=new ContentKey(bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Assert.True(await VerifiedByteComparison.CompareAsync(a,b,key,CancellationToken.None));
    }
    private sealed class ShortReadStream(byte[] bytes,int chunk) : MemoryStream(bytes)
    {
        public override bool CanSeek=>false;
        public override long Seek(long offset,SeekOrigin origin)=>throw new NotSupportedException();
        public override long Position {get=>throw new NotSupportedException();set=>throw new NotSupportedException();}
        public override ValueTask<int> ReadAsync(Memory<byte> buffer,CancellationToken ct=default)=>base.ReadAsync(buffer[..Math.Min(buffer.Length,chunk)],ct);
    }
    [Fact]
    public async Task EqualBytes_WithWrongExpectedKey_AreRejected()
    {
        using var a=new MemoryStream("abc"u8.ToArray());using var b=new MemoryStream("abc"u8.ToArray());
        Assert.False(await VerifiedByteComparison.CompareAsync(a,b,new ContentKey(3,new string('a',64)),CancellationToken.None));
    }
    [Fact]
    public async Task CompareAndHash_ConsumesEachStreamOnce_AndReportsActualReads()
    {
        var bytes=Enumerable.Range(0,130001).Select(i=>(byte)i).ToArray();using var a=new CountingStream(new MemoryStream(bytes));using var b=new CountingStream(new MemoryStream(bytes));
        long reported=0;var key=new ContentKey(bytes.Length,Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Assert.True(await VerifiedByteComparison.CompareAsync(a,b,key,CancellationToken.None,n=>reported+=n));
        Assert.Equal(bytes.Length,a.BytesRead);Assert.Equal(bytes.Length,b.BytesRead);Assert.Equal(bytes.Length*2,reported);
    }
    [Fact]
    public async Task ManyDestinationCandidates_StopsAtFirstVerifiedCopy()
    {
        using var workspace=new TemporaryWorkspace();var a=WindowsFixture.CreateRoot(workspace,"source");var b=WindowsFixture.CreateRoot(workspace,"destination");
        await File.WriteAllTextAsync(Path.Combine(a,"source"),"abc");for(var i=0;i<12;i++) await File.WriteAllTextAsync(Path.Combine(b,$"copy{i:D2}"),"abc");
        var comparer=new CountingComparer();var result=await new PlanningService(comparer:comparer).BuildAsync(new(a,b,BackupMode.Backup,[]),CancellationToken.None);
        Assert.Equal(ActionKind.ReuseExisting,Assert.Single(result.Plan.Actions).Kind);Assert.Equal(1,comparer.Calls);
        Assert.Equal(11,result.Plan.Summary.PossibleDuplicateCopies);Assert.Equal(0,result.Plan.Summary.ExistingDuplicateCopies);
        var csv=Path.Combine(workspace.RootPath,"candidates.csv");await new PlanReportExporter().ExportAsync(result,csv,CancellationToken.None);
        Assert.Contains("Có thể trùng (chưa đối chiếu bytes)",await File.ReadAllTextAsync(csv));
    }
    [Fact]
    public async Task CompareAndHash_RejectsMismatchWrongLengthAndCancellation()
    {
        var key=new ContentKey(3,Convert.ToHexStringLower(SHA256.HashData("abc"u8)));
        using var a=new MemoryStream("abc"u8.ToArray());using var b=new MemoryStream("xyz"u8.ToArray());
        Assert.False(await VerifiedByteComparison.CompareAsync(a,b,key,CancellationToken.None));
        a.Position=0;b.Position=0;using var cancelled=new CancellationTokenSource();cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>VerifiedByteComparison.CompareAsync(a,b,key,cancelled.Token));
        using var shortFile=new MemoryStream("ab"u8.ToArray());a.Position=0;
        Assert.False(await VerifiedByteComparison.CompareAsync(a,shortFile,key,CancellationToken.None));
    }
    [Fact]
    public async Task ReuseExisting_ReadsSourceAndCandidateOnceDuringExecution()
    {
        using var workspace=new TemporaryWorkspace();var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await File.WriteAllTextAsync(Path.Combine(destination,"existing.txt"),"abc");var plan=(await SafeCopyTests.Plan(source,destination)).Plan;
        Assert.Equal(ActionKind.ReuseExisting,Assert.Single(plan.Actions).Kind);var io=new CountingIO();
        var result=await new BackupExecutor(io).ExecuteAsync(plan,null,CancellationToken.None);
        Assert.True(result.IsComplete,result.Error);Assert.Equal(3,io.Reads[Path.Combine(source,"file.txt")].Sum(s=>s.BytesRead));Assert.Equal(3,io.Reads[Path.Combine(destination,"existing.txt")].Sum(s=>s.BytesRead));
    }
    private sealed class CountingComparer : IByteComparer
    {public int Calls;public Task<bool> AreEqualAsync(Stream a,Stream b,CancellationToken ct) {Calls++;return new StreamingByteComparer().AreEqualAsync(a,b,ct);}}
    internal sealed class CountingIO : BackupFileIO
    {
        internal Dictionary<string,List<CountingStream>> Reads {get;}=new(StringComparer.OrdinalIgnoreCase);
        public override Stream OpenRead(SafeFileHandle handle,string path) {var stream=new CountingStream(base.OpenRead(handle,path));if(!Reads.TryGetValue(path,out var values)) Reads[path]=values=[];values.Add(stream);return stream;}
    }
    internal sealed class CountingStream(Stream inner) : Stream
    {
        public long BytesRead;public override bool CanRead=>inner.CanRead;public override bool CanSeek=>inner.CanSeek;public override bool CanWrite=>false;public override long Length=>inner.Length;public override long Position {get=>inner.Position;set=>inner.Position=value;}
        public override int Read(byte[] b,int o,int c) {var n=inner.Read(b,o,c);BytesRead+=n;return n;}
        public override async ValueTask<int> ReadAsync(Memory<byte> b,CancellationToken ct=default) {var n=await inner.ReadAsync(b,ct);BytesRead+=n;return n;}
        public override long Seek(long o,SeekOrigin s)=>inner.Seek(o,s);public override void Flush()=>inner.Flush();public override void SetLength(long l)=>throw new NotSupportedException();public override void Write(byte[] b,int o,int c)=>throw new NotSupportedException();protected override void Dispose(bool disposing) {if(disposing) inner.Dispose();base.Dispose(disposing);}
    }
}
