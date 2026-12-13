using System.Diagnostics;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Recovery;

namespace SmartBackupMove.IntegrationTests;

public class RecoveryInspectionTests
{
    [Theory]
    [InlineData("AfterCopyIntent",OperationState.CopyIntent,false,false)]
    [InlineData("DuringCopy",OperationState.Copying,true,false)]
    [InlineData("AfterStagingVerified",OperationState.StagingVerified,true,false)]
    [InlineData("AfterRename",OperationState.StagingVerified,false,true)]
    [InlineData("AfterMapping",OperationState.MappingCommitted,false,true)]
    public async Task ProcessCrash_RestartInspectionIsReadOnlyAndFindsDurableState(string point,OperationState expected,bool stage,bool final)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,_)=await SafeCopyTests.Fixture(workspace);
        await Crash(workspace,source,destination,"backup",point);
        var before=BackupStoreTests.Capture(destination);
        var report=await new RecoveryService(destination).InspectAsync(CancellationToken.None);
        Assert.True(report.Error is null,report.Error); Assert.True(report.BlocksBackup);
        var item=Assert.Single(report.Items.Where(i=>i.Kind==RecoveryKind.InterruptedOperation));
        Assert.Equal(expected,item.State); Assert.Equal(stage,item.StagingExists); Assert.Equal(final,item.FinalExists);
        var after=BackupStoreTests.Capture(destination);
        Assert.True(before.SequenceEqual(after),"Thay đổi: "+string.Join(" | ",before.Except(after).Concat(after.Except(before))));
        Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(source,"file.txt")));
    }

    [Fact]
    public async Task RealCrashWal_ExplicitReconciliationRestoresPreviewWithoutLosingCatalogRows()
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        await Crash(workspace,source,destination,"wal","");
        Assert.True(new FileInfo(Path.Combine(destination,".smartbackup","catalog.db-wal")).Length>0);
        Assert.False((await SafeCopyTests.Plan(source,destination)).Plan.IsExecutable);
        var before=BackupStoreTests.Capture(destination);
        var service=new RecoveryService(destination);
        var inspect=await service.InspectAsync(CancellationToken.None);
        Assert.True(inspect.RequiresReconciliation);
        Assert.Equal(before,BackupStoreTests.Capture(destination));
        var reconciled=await service.ReconcileStoreAsync(CancellationToken.None);
        Assert.Null(reconciled.Error); Assert.False(reconciled.RequiresReconciliation);
        Assert.True((await SafeCopyTests.Plan(source,destination)).Plan.IsExecutable);
        var snapshot=await BaselineBackupTests.Read(destination);
        Assert.Single(snapshot.Mappings); Assert.Single(snapshot.Jobs);
        Assert.Equal(new DateTimeOffset(2026,12,12,12,34,56,TimeSpan.Zero),Assert.Single(snapshot.Locations).VerifiedUtc);
    }

    [Theory]
    [InlineData("header")]
    [InlineData("truncated")]
    [InlineData("checksum")]
    public async Task CorruptWal_RefusesReconciliationWithoutChangingOriginalTree(string damage)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        await BaselineBackupTests.Run(plan);
        await Crash(workspace,source,destination,"wal","");
        using(var wal=new FileStream(Path.Combine(destination,".smartbackup","catalog.db-wal"),FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {
            if(damage=="truncated") wal.SetLength(wal.Length-1);
            else
            {
                wal.Position=damage=="header" ? 0 : wal.Length-1;
                var position=wal.Position; var value=wal.ReadByte(); wal.Position=position; wal.WriteByte((byte)(value^0xff));
            }
            wal.Flush(true);
        }
        var before=BackupStoreTests.Capture(destination);
        var service=new RecoveryService(destination);
        Assert.NotNull((await service.InspectAsync(CancellationToken.None)).Error);
        Assert.NotNull((await service.ReconcileStoreAsync(CancellationToken.None)).Error);
        Assert.Equal(before,BackupStoreTests.Capture(destination));
        Assert.False((await SafeCopyTests.Plan(source,destination)).Plan.IsExecutable);
    }

    internal static async Task Crash(TemporaryWorkspace workspace,string source,string destination,string mode,string point)
    {
        var configuration=new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;
        var host=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"..","..","..","..","SmartBackupMove.CrashHost","bin",configuration,"net10.0-windows","SmartBackupMove.CrashHost.dll"));
        var start=new ProcessStartInfo("dotnet"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{host,workspace.RootPath,source,destination,mode,point}) start.ArgumentList.Add(arg);
        using var process=Process.Start(start)!;
        var output=process.StandardOutput.ReadToEndAsync(); var error=process.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await process.WaitForExitAsync(timeout.Token);
        Assert.True(process.ExitCode!=0,$"Host không bị crash: {await output} {await error}");
        Assert.True(File.Exists(Path.Combine(destination,".smartbackup","catalog.db")),await error);
    }
}
