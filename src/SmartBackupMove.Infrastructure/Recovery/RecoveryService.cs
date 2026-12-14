using SmartBackupMove.Core.Models;
using System.Collections.Immutable;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Windows;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Cleanup;

namespace SmartBackupMove.Infrastructure.Recovery;

public sealed partial class RecoveryService
{
    private readonly string destinationRoot;
    private readonly BackupFileIO io;
    public RecoveryService(string destinationRoot,BackupFileIO? fileIO=null) {this.destinationRoot=destinationRoot; io=fileIO??new();}
    public Task<RecoveryReport> InspectAsync(CancellationToken ct) => Task.Run(async ()=>
    {
        try
        {
            var snapshot=await SqliteBackupCatalog.ReadForInspectionAsync(destinationRoot,ct).ConfigureAwait(false);
            if(snapshot is null) return new RecoveryReport([],false,true,null);
            using var root=DirectoryReadLease.Acquire(destinationRoot,ct);
            var identity=NativeMethods.GetInfo(root.RootHandle,destinationRoot).Identity;
            if(!VolumeMatches(snapshot,identity)) return new RecoveryReport([],true,false,"Volume/root đích khác catalog; chọn lại đúng kho, không ghi.");
            var items=ImmutableArray.CreateBuilder<RecoveryItem>();
            var locations=snapshot.Locations.ToDictionary(l=>l.LocationId);
            foreach(var job in snapshot.Jobs.Where(j=>!j.ManifestDurable && !j.RecoveryResolved))
            {
                ct.ThrowIfCancellationRequested();
                var mappings=snapshot.Mappings.Where(m=>m.JobId==job.JobId).ToArray();
                items.Add(new(job.JobId,null,null,RecoveryKind.IncompleteJob,job.Status,
                    $"Job chưa đầy đủ: {mappings.Length} mapping đã commit; chỉ phục hồi theo lựa chọn.",false,false,false,false,
                    mappings.Length>0 ? [RecoveryAction.FinalizePartialManifest] : [RecoveryAction.AcknowledgeJob]));
                foreach(var op in snapshot.Operations.Where(o=>o.JobId==job.JobId && o.Resolution=="Pending"))
                {
                    var stage=StagingPath(op);
                    var final=op.FinalRelativePath is null ? null : BackupRunContext.DataPath(destinationRoot,op.FinalRelativePath,true);
                    var mapping=mappings.SingleOrDefault(m=>m.SourceRelativePath.Equals(op.SourceRelativePath,StringComparison.OrdinalIgnoreCase));
                    var location=mapping is null ? null : locations[mapping.LocationId];
                    var stageExists=stage is not null && Path.Exists(stage);
                    var finalExists=final is not null && Path.Exists(final);
                    var stageVerified=stageExists && op.StagingIdentity is not null && op.ExpectedContentKey is not null &&
                        await VerifyAsync(stage!,op.StagingIdentity,op.ExpectedContentKey,ct).ConfigureAwait(false);
                    var expectedIdentity=location?.Identity ?? op.StagingIdentity;
                    var key=location?.ContentKey ?? op.ExpectedContentKey;
                    var finalVerified=finalExists && expectedIdentity is not null && key is not null && await VerifyAsync(final!,expectedIdentity,key,ct).ConfigureAwait(false);
                    var actions=ImmutableArray.CreateBuilder<RecoveryAction>();
                    if(mapping is null)
                    {
                        actions.Add(RecoveryAction.MarkOrphaned);
                        if(stageVerified) actions.Add(RecoveryAction.ResumeStaging);
                        if(stageExists && op.StagingIdentity is not null) actions.Add(RecoveryAction.DiscardStaging);
                        if(finalVerified && op.StagingIdentity is not null) actions.Add(RecoveryAction.AdoptFinal);
                    }
                    items.Add(new(job.JobId,op.OperationId,null,RecoveryKind.InterruptedOperation,op.State,
                        $"{op.SourceRelativePath}: {op.State}; staging {(stageExists ? "còn" : "không có")}, final {(finalExists ? "còn" : "không có")}. {op.ErrorCode}",
                        stageExists,finalExists,stageVerified,finalVerified,actions.ToImmutable()));
                }
            }
            foreach(var location in snapshot.Locations.Where(l=>!l.RecoveryAcknowledged && snapshot.Mappings.Any(m=>m.LocationId==l.LocationId)))
            {
                if(location.State==LocationState.Committed && await VerifyAsync(BackupRunContext.DataPath(destinationRoot,location.DestinationRelativePath,true),location.Identity,location.ContentKey,ct).ConfigureAwait(false)) continue;
                var mapping=snapshot.Mappings.First(m=>m.LocationId==location.LocationId);
                items.Add(new(mapping.JobId,null,location.LocationId,RecoveryKind.MissingLocation,OperationState.NeedsRecovery,
                    $"Thiếu/đổi bản sao: {location.DestinationRelativePath}; cần vô hiệu location và giữ nguồn.",false,false,false,false,[RecoveryAction.InvalidateLocation]));
            }
            foreach(var cleanup in snapshot.CleanupOperations.Where(c=>c.State!=OperationState.SourceRestored))
            {
                var mapping=snapshot.Mappings.Single(m=>m.MappingId==cleanup.MappingId);
                var sourceRoot=snapshot.Roots.Single(r=>r.RootId==mapping.SourceRootId);
                var original=false; var quarantined=false; var owned=false; string? error=null;
                try
                {
                    using var sourceLease=DirectoryReadLease.Acquire(sourceRoot.DisplayPath,ct);
                    if(NativeMethods.GetInfo(sourceLease.RootHandle,sourceRoot.DisplayPath).Identity!=sourceRoot.Identity) throw new IOException("Source root identity khác catalog.");
                    original=await VerifyAsync(BackupRunContext.DataPath(sourceRoot.DisplayPath,cleanup.UndoRelativePath??cleanup.OriginalRelativePath,false),cleanup.SourceIdentity,mapping.ContentKey,ct).ConfigureAwait(false);
                    // Marker mới xác nhận quarantine ngoài source. Dữ liệu P7 cũ vẫn chỉ quan sát.
                    using var ownerHandle=NativeMethods.OpenData(Path.Combine(destinationRoot,".smartbackup","owner.json"));
                    using var ownerStream=new FileStream(ownerHandle,FileAccess.Read);
                    var owner=BackupStoreSession.ReadOwner(ownerStream);
                    using var quarantineLease=QuarantineLease.Open(QuarantineLease.RootFor(cleanup),owner.StoreId,sourceRoot.Identity,false,ct);
                    owned=true;
                    quarantined=await VerifyAsync(cleanup.QuarantinePath,cleanup.SourceIdentity,mapping.ContentKey,ct).ConfigureAwait(false);
                }
                catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or System.Text.Json.JsonException) {error=ex.Message;}
                if(!owned)
                {
                    // Tương thích quan sát journal P7: không marker thì tuyệt đối không cấp hành động đổi tên.
                    try
                    {
                        var q=WindowsPathGuard.Normalize(cleanup.QuarantinePath);
                        if(WindowsPathGuard.IsWithin(q,WindowsPathGuard.Normalize(sourceRoot.DisplayPath))&&Path.GetRelativePath(sourceRoot.DisplayPath,q).Split(Path.DirectorySeparatorChar).Any(p=>Guid.TryParse(p,out var id)&&id==cleanup.OperationId))
                            quarantined=await VerifyAsync(q,cleanup.SourceIdentity,mapping.ContentKey,ct).ConfigureAwait(false);
                    }
                    catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException) {error=ex.Message;}
                }
                var actions=ImmutableArray.CreateBuilder<RecoveryAction>();
                if(owned&&quarantined) {actions.Add(RecoveryAction.UndoQuarantine);if(cleanup.State!=OperationState.UndoIntent) actions.Add(RecoveryAction.UndoQuarantineToAlternative);}
                if(owned&&original&&!quarantined&&error is null&&cleanup.State==OperationState.UndoIntent) actions.Add(RecoveryAction.AcknowledgeUndo);
                if(owned&&original&&!quarantined&&error is null&&cleanup.State==OperationState.CleanupIntent) actions.Add(RecoveryAction.AcknowledgeSourceKept);
                var message=original&&!quarantined ? "Chưa dọn hoặc đã hoàn tác; chỉ xác nhận hoàn tác nếu có UndoIntent." : quarantined ? "Đã vào quarantine; chỉ hoàn tác khi marker hợp lệ. Dung lượng ổ nguồn CHƯA được giải phóng." : "Dừng kiểm tra; nguồn/quarantine không đủ chứng cứ.";
                items.Add(new(mapping.JobId,cleanup.OperationId,null,RecoveryKind.Cleanup,cleanup.State,
                    message+" "+error+" "+cleanup.ErrorCode,false,false,false,false,actions.ToImmutable()){SourceMatches=original,QuarantineMatches=quarantined,BlocksNewJobs=cleanup.State!=OperationState.SourceQuarantined||!owned||!quarantined||error is not null});
            }
            var wal=Path.Combine(destinationRoot,".smartbackup","catalog.db-wal");
            return new RecoveryReport(items.ToImmutable(),File.Exists(wal)&&new FileInfo(wal).Length>0,true,null){DestinationIdentity=identity};
        }
        catch(OperationCanceledException) {throw;}
        catch(Exception ex) {return new RecoveryReport([],true,true,$"Không Inspect được kho: {ex.GetType().Name}: {ex.Message}");}
    },ct);

    public async Task<RecoveryReport> ReconcileStoreAsync(CancellationToken ct)
    {
        var before=await InspectAsync(ct).ConfigureAwait(false);
        if(before.Error is not null || !before.VolumeMatches) return before;
        if(before.DestinationIdentity is null) return before with {Error="Không có catalog đã Inspect để đối soát; không tạo kho."};
        try
        {
            io.Checkpoint("RecoveryAfterInspect",Guid.Empty);
            await using(var session=await BackupStoreSession.OpenForRecoveryAsync(destinationRoot,before.DestinationIdentity,ct).ConfigureAwait(false))
            {
                var catalog=await SqliteBackupCatalog.OpenAsync(session,ct).ConfigureAwait(false);
                RequireVolume(await catalog.ReadAsync(ct).ConfigureAwait(false),session.DestinationIdentity);
                await catalog.CheckpointAsync(ct).ConfigureAwait(false);
            }
            return await InspectAsync(ct).ConfigureAwait(false);
        }
        catch(OperationCanceledException) {throw;}
        catch(Exception ex) {return before with {Error=$"Đối soát thất bại: {ex.GetType().Name}: {ex.Message}"};}
    }

    private static bool VolumeMatches(CatalogSnapshot snapshot,FileIdentity identity) => snapshot.Jobs.All(j=>snapshot.Roots.Single(r=>r.RootId==j.DestinationRootId).Identity==identity);
    private static void RequireVolume(CatalogSnapshot snapshot,FileIdentity identity)
    {if(!VolumeMatches(snapshot,identity)) throw new IOException("Volume/root đích khác catalog; không tiếp tục.");}
    private string? StagingPath(JournalOperation op)
    {
        var relative=@".smartbackup\staging\"+op.OperationId+".tmp";
        return op.StagingRelativePath?.Equals(relative,StringComparison.OrdinalIgnoreCase)==true ? Path.Combine(destinationRoot,relative) : null;
    }
    private static async Task<bool> VerifyAsync(string path,FileIdentity identity,ContentKey key,CancellationToken ct)
    {
        var location=new ContentLocation(Guid.NewGuid(),Guid.NewGuid(),key,Path.GetFileName(path),identity,DateTimeOffset.UtcNow,LocationState.Committed);
        await using var proof=await BaselineFileSession.OpenAsync(Path.GetDirectoryName(path)!,location,ct).ConfigureAwait(false);
        return proof.State==VerificationState.BytesEqual;
    }
}
