using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using Xunit.Abstractions;

namespace SmartBackupMove.IntegrationTests;

public class BackupLargeFileTests(ITestOutputHelper output)
{
    [Fact]
    public async Task OneGiBFile_RealBackupKeepsManagedMemoryBounded()
    {
        using var workspace=new TemporaryWorkspace();
        var source=WindowsFixture.CreateRoot(workspace,"source");
        var destination=WindowsFixture.CreateRoot(workspace,"destination");
        const long length=1024L*1024*1024;
        var path=Path.Combine(source,"one-gib.bin");
        await using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {output.SetLength(length); await output.FlushAsync(); output.Flush(true);}
        var plan=(await SafeCopyTests.Plan(source,destination)).Plan;
        var before=SafeCopyTests.Hash(path);
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        var baseline=GC.GetTotalMemory(true);
        long peak=baseline;
        var progress=new ImmediateProgress(value=>peak=Math.Max(peak,GC.GetTotalMemory(false)));
        var result=await new BackupExecutor().ExecuteAsync(plan,progress,CancellationToken.None);
        peak=Math.Max(peak,GC.GetTotalMemory(false));
        Assert.True(result.IsComplete,result.Error);
        Assert.Equal(length,new FileInfo(Path.Combine(destination,"one-gib.bin")).Length);
        Assert.Equal(before,SafeCopyTests.Hash(path));
        Assert.Equal(before,SafeCopyTests.Hash(Path.Combine(destination,"one-gib.bin")));
        output.WriteLine($"RealFileBytes={length}; ManagedBaselineBytes={baseline}; ManagedPeakBytes={peak}; ManagedGrowthBytes={peak-baseline}; BoundBytes={64L*1024*1024}");
        Assert.True(peak-baseline<64L*1024*1024,$"Managed memory tăng {peak-baseline:N0} byte khi backup 1 GiB.");
    }
    private sealed class ImmediateProgress(Action<JobProgress> report) : IProgress<JobProgress>
    {public void Report(JobProgress value)=>report(value);}
}
