using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Cleanup;
using SmartBackupMove.Infrastructure.Recovery;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.IntegrationTests;

public sealed class NativeMoveFactAttribute : FactAttribute
{public NativeMoveFactAttribute() {Skip=TwoVolumeFixture.UnavailableReason();}}
public sealed class NativeMoveTheoryAttribute : TheoryAttribute
{public NativeMoveTheoryAttribute() {Skip=TwoVolumeFixture.UnavailableReason();}}

public class MoveTwoVolumeTests
{
    [NativeMoveFact]
    public async Task NativeMoveAndUndo_PreservesIdentityAndBothCopies()
    {
        using var f=new TwoVolumeFixture();var request=await f.Backup();var service=new SourceQuarantineService(true);
        CleanupResult result;
        await using(var session=await service.VerifyAsync(request,CancellationToken.None)) result=await service.MoveAsync(session,session.Token,CancellationToken.None);
        Assert.True(result.Succeeded,result.Error);Assert.False(File.Exists(f.File));Assert.Equal("abc",await File.ReadAllTextAsync(result.QuarantinePath!));Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(f.Destination,"file.txt")));
        Assert.True((await new SourceQuarantineService().UndoAsync(f.Destination,result.OperationId,null,CancellationToken.None)).Succeeded);
        Assert.Equal("abc",await File.ReadAllTextAsync(f.File));
    }
    [NativeMoveTheory]
    [InlineData("stale-index")]
    [InlineData("missing-destination")]
    [InlineData("edited-destination")]
    [InlineData("swapped-source")]
    [InlineData("backup-mode")]
    [InlineData("stale-confirmation")]
    [InlineData("manifest-not-durable")]
    [InlineData("pending-recovery")]
    public async Task ChangedEvidence_NeverQuarantinesSource(string scenario)
    {
        using var f=new TwoVolumeFixture();var request=await f.Backup();
        switch(scenario)
        {
            case "stale-index": await BaselineBackupTests.Run((await SafeCopyTests.Plan(f.Source,f.Destination)).Plan);break;
            case "missing-destination": File.Move(Path.Combine(f.Destination,"file.txt"),Path.Combine(f.Destination,"retained.txt"),false);break;
            case "edited-destination": await File.WriteAllTextAsync(Path.Combine(f.Destination,"file.txt"),"xyz");break;
            case "swapped-source": File.Move(f.File,Path.Combine(f.Source,"retained.txt"),false);await File.WriteAllTextAsync(f.File,"abc");break;
            case "backup-mode":request=request with {Mode=BackupMode.Backup};break;
            case "stale-confirmation":request=request with {ConfirmedUtc=DateTimeOffset.UtcNow.AddHours(-1)};break;
            case "manifest-not-durable":
                using(var db=CatalogRecoveryTests.OpenRaw(Path.Combine(f.Destination,".smartbackup"))) CatalogRecoveryTests.Execute(db,"UPDATE Jobs SET ManifestDurable=0;");break;
            case "pending-recovery":
                using(var db=CatalogRecoveryTests.OpenRaw(Path.Combine(f.Destination,".smartbackup"))) CatalogRecoveryTests.Execute(db,"UPDATE ContentLocations SET State='Invalid',RecoveryAcknowledged=0;");break;
        }
        var before=await File.ReadAllBytesAsync(f.File);
        await Assert.ThrowsAnyAsync<Exception>(()=>new SourceQuarantineService(true).VerifyAsync(request,CancellationToken.None));
        Assert.Equal(before,await File.ReadAllBytesAsync(f.File));Assert.False(Directory.Exists(f.Quarantine));
    }
    [NativeMoveFact]
    public async Task LiveSession_RejectsCompetingWriterAndParentRenameOrJunctionReplacement()
    {
        using var f=new TwoVolumeFixture();var request=await f.Backup();var service=new SourceQuarantineService(true);
        await using var session=await service.VerifyAsync(request,CancellationToken.None);
        Assert.Throws<IOException>(()=>new FileStream(f.File,FileMode.Open,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete));
        Assert.Throws<IOException>(()=>Directory.Move(f.Source,f.Source+"-renamed"));
        // Junction replacement requires removing/renaming this parent first; its lease denies that prerequisite.
        Assert.Throws<IOException>(()=>Directory.Delete(f.Source));
    }
    [NativeMoveFact]
    public async Task CancellationBeforeRename_KeepsSourceAndConsumesToken()
    {
        using var f=new TwoVolumeFixture();var request=await f.Backup();var service=new SourceQuarantineService(true);using var cancel=new CancellationTokenSource();
        await using(var session=await service.VerifyAsync(request,CancellationToken.None))
        {
            cancel.Cancel();Assert.False((await service.MoveAsync(session,session.Token,cancel.Token)).Succeeded);
            Assert.False((await service.MoveAsync(session,session.Token,CancellationToken.None)).Succeeded);
        }
        Assert.Equal("abc",await File.ReadAllTextAsync(f.File));
    }
    [NativeMoveTheory]
    [InlineData("cancel")]
    [InlineData("occupied")]
    public async Task InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource(string scenario)
    {
        using var f=new TwoVolumeFixture();var request=await f.Backup();using var cancel=new CancellationTokenSource();
        var service=new SourceQuarantineService(true,new AfterIntent(id=>
        {
            if(scenario=="cancel") cancel.Cancel();
            else System.IO.File.WriteAllText(Path.Combine(f.Quarantine,id.ToString(),"content"),"winner");
        }));CleanupResult result;
        await using(var session=await service.VerifyAsync(request,CancellationToken.None)) result=await service.MoveAsync(session,session.Token,cancel.Token);
        Assert.False(result.Succeeded);Assert.Equal("abc",await File.ReadAllTextAsync(f.File));
        var recovery=new RecoveryService(f.Destination);var report=await recovery.InspectAsync(CancellationToken.None);
        Assert.Contains(report.Items,i=>i.OperationId==result.OperationId&&i.Actions.Contains(RecoveryAction.AcknowledgeSourceKept));
        var ack=await recovery.ExecuteAsync(RecoveryAction.AcknowledgeSourceKept,request.JobId,result.OperationId,null,CancellationToken.None);
        Assert.True(ack.Succeeded,ack.Error);Assert.False((await recovery.InspectAsync(CancellationToken.None)).BlocksBackup);
        if(scenario=="occupied") Assert.Equal("winner",await File.ReadAllTextAsync(result.QuarantinePath!));
    }
    private sealed class AfterIntent(Action<Guid> action) : BackupFileIO
    {public override void Checkpoint(string point,Guid id) {if(point=="CleanupAfterIntent") action(id);}}
    [NativeMoveFact]
    public async Task FaultAfterRenameBeforeJournal_RecoveryOffersExplicitUndoWithoutOverwrite()
    {
        using var f=new TwoVolumeFixture();var request=await f.Backup();var service=new SourceQuarantineService(true,new RenameFault());CleanupResult result;
        await using(var session=await service.VerifyAsync(request,CancellationToken.None)) result=await service.MoveAsync(session,session.Token,CancellationToken.None);
        Assert.False(result.Succeeded);Assert.Contains("IOException",result.Error);Assert.False(File.Exists(f.File));
        var report=await new RecoveryService(f.Destination).InspectAsync(CancellationToken.None);
        Assert.Contains(report.Items,i=>i.OperationId==result.OperationId&&i.QuarantineMatches&&i.Actions.Contains(RecoveryAction.UndoQuarantine));
        await File.WriteAllTextAsync(f.File,"winner");
        Assert.False((await new SourceQuarantineService().UndoAsync(f.Destination,result.OperationId,null,CancellationToken.None)).Succeeded);
        var undo=await new SourceQuarantineService().UndoAsync(f.Destination,result.OperationId,"alternate.txt",CancellationToken.None);
        Assert.True(undo.Succeeded,undo.Error);Assert.Equal("winner",await File.ReadAllTextAsync(f.File));Assert.Equal("abc",await File.ReadAllTextAsync(Path.Combine(f.Source,"alternate.txt")));
    }
    private sealed class RenameFault : BackupFileIO
    {public override void Checkpoint(string point,Guid id) {if(point=="CleanupAfterRename") throw new IOException("crash fixture after source handle rename");}}
}

internal sealed class TwoVolumeFixture : IDisposable
{
    private readonly string id=Guid.NewGuid().ToString("N");
    private readonly List<DirectoryReadLease> leases=[];
    private readonly List<string> owned=[];
    internal string Source {get;}
    internal string Destination {get;}
    internal string Quarantine {get;}
    internal string File => Path.Combine(Source,"file.txt");
    internal static string? UnavailableReason()
    {
        try
        {
            var source=Environment.GetEnvironmentVariable("SBM_TEST_SRC_ROOT");var target=Environment.GetEnvironmentVariable("SBM_TEST_DST_ROOT");
            if(string.IsNullOrWhiteSpace(source)||string.IsNullOrWhiteSpace(target)) return "Thiếu SBM_TEST_SRC_ROOT / SBM_TEST_DST_ROOT; MoveFeatureVerified=false.";
            if(!Directory.Exists(source)||!Directory.Exists(target)) return $"Thư mục hai volume không tồn tại: {source}; {target}. Không tạo root; MoveFeatureVerified=false.";
            using var a=DirectoryReadLease.Acquire(source,CancellationToken.None);using var b=DirectoryReadLease.Acquire(target,CancellationToken.None);
            if(NativeMethods.GetInfo(a.RootHandle,source).Identity.VolumeId==NativeMethods.GetInfo(b.RootHandle,target).Identity.VolumeId) return "Hai thư mục cùng volume; MoveFeatureVerified=false.";
            if(!new DriveInfo(Path.GetPathRoot(source)!).DriveFormat.Equals("NTFS",StringComparison.OrdinalIgnoreCase)||!new DriveInfo(Path.GetPathRoot(target)!).DriveFormat.Equals("NTFS",StringComparison.OrdinalIgnoreCase)) return "Cần hai volume NTFS; MoveFeatureVerified=false.";
            return null;
        }
        catch(Exception ex) {return $"Không xác minh được root hai volume: {ex.Message}; MoveFeatureVerified=false.";}
    }
    internal TwoVolumeFixture()
    {
        if(UnavailableReason() is {} error) throw new InvalidOperationException(error);
        var a=Path.GetFullPath(Environment.GetEnvironmentVariable("SBM_TEST_SRC_ROOT")!);var b=Path.GetFullPath(Environment.GetEnvironmentVariable("SBM_TEST_DST_ROOT")!);
        leases.Add(DirectoryReadLease.Acquire(a,CancellationToken.None));leases.Add(DirectoryReadLease.Acquire(b,CancellationToken.None));
        var sourceHome=CreateMarked(a);var destinationHome=CreateMarked(b);
        Source=Path.Combine(sourceHome,"source");Destination=Path.Combine(destinationHome,"destination");Quarantine=Path.Combine(sourceHome,"quarantine");
        Directory.CreateDirectory(Source);Directory.CreateDirectory(Destination);
    }
    private string CreateMarked(string parent)
    {
        var path=Path.Combine(parent,"SBM-P9-"+id);NativeMethods.CreateNewDirectory(path);owned.Add(path);
        using var stream=new FileStream(Path.Combine(path,".smartbackup-test-owner"),FileMode.CreateNew,FileAccess.Write,FileShare.None);using var writer=new StreamWriter(stream);writer.Write(id);return path;
    }
    internal async Task<CleanupRequest> Backup()
    {
        await System.IO.File.WriteAllTextAsync(File,"abc");var plan=(await SafeCopyTests.Plan(Source,Destination)).Plan;var result=await BaselineBackupTests.Run(plan);
        var mapping=Assert.Single((await BaselineBackupTests.Read(Destination)).Mappings);
        return new(Destination,result.JobId,mapping.MappingId,plan.PlanDigest,Quarantine,BackupMode.Move,true,true,DateTimeOffset.UtcNow);
    }
    public void Dispose()
    {
        try
        {
            foreach(var path in owned)
            {
                var resolved=Path.GetFullPath(path);var parent=Path.GetDirectoryName(resolved)!;
                var marker=Path.Combine(resolved,".smartbackup-test-owner");
                var allowed=new[]{Environment.GetEnvironmentVariable("SBM_TEST_SRC_ROOT"),Environment.GetEnvironmentVariable("SBM_TEST_DST_ROOT")};
                if(!allowed.Any(p=>p is not null&&Path.GetFullPath(p).TrimEnd('\\').Equals(parent.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))||Path.GetFileName(resolved)!="SBM-P9-"+id||
                    (System.IO.File.GetAttributes(resolved)&FileAttributes.ReparsePoint)!=0||(System.IO.File.GetAttributes(marker)&FileAttributes.ReparsePoint)!=0||System.IO.File.ReadAllText(marker)!=id) throw new IOException("Fixture boundary/marker không đúng; không dọn.");
                if((System.IO.File.GetAttributes(resolved)&FileAttributes.ReparsePoint)!=0||Directory.EnumerateFileSystemEntries(resolved,"*",new EnumerationOptions{RecurseSubdirectories=true,AttributesToSkip=0}).Any(p=>(System.IO.File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)) throw new IOException("Fixture chứa reparse; không dọn.");
                Directory.Delete(resolved,true);
            }
        }
        finally {foreach(var lease in leases) lease.Dispose();}
    }
}
