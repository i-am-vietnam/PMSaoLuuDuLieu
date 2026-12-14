using System.Collections.Immutable;
using System.Text.Json;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.Recovery;

public sealed partial class RecoveryService
{
    public Task<RecoveryActionResult> ExecuteAsync(RecoveryAction action,Guid jobId,Guid? operationId,Guid? locationId,CancellationToken ct,string? alternativeRelativePath=null) => Task.Run(async ()=>
    {
        try
        {
            var inspect=await InspectAsync(ct).ConfigureAwait(false);
            if(inspect.Error is not null || !inspect.VolumeMatches) return new RecoveryActionResult(false,inspect.Error??"Sai volume/root; chọn lại kho.");
            if(!inspect.Items.Any(i=>i.JobId==jobId && i.OperationId==operationId && i.LocationId==locationId && i.Actions.Contains(action)))
                return new RecoveryActionResult(false,"Hành động không phù hợp mục recovery hiện tại; cần kiểm tra lại.");
            if(action is RecoveryAction.UndoQuarantine or RecoveryAction.UndoQuarantineToAlternative or RecoveryAction.AcknowledgeUndo or RecoveryAction.AcknowledgeSourceKept)
            {
                if(action==RecoveryAction.UndoQuarantineToAlternative&&string.IsNullOrWhiteSpace(alternativeRelativePath)) return new(false,"Phải chọn đường dẫn nguồn tương đối khác.");
                var undo=await new Cleanup.SourceQuarantineService(io).UndoAsync(destinationRoot,operationId!.Value,action==RecoveryAction.UndoQuarantineToAlternative?alternativeRelativePath:null,ct).ConfigureAwait(false);
                return new(undo.Succeeded,undo.Error);
            }
            io.Checkpoint("RecoveryAfterInspect",jobId);
            await using var session=await BackupStoreSession.OpenForRecoveryAsync(destinationRoot,inspect.DestinationIdentity ?? throw new IOException("Thiếu identity đã Inspect."),ct).ConfigureAwait(false);
            var catalog=await SqliteBackupCatalog.OpenAsync(session,ct).ConfigureAwait(false);
            var snapshot=await catalog.ReadAsync(ct).ConfigureAwait(false);
            RequireVolume(snapshot,io.ReadRootIdentity(destinationRoot,ct));
            var job=snapshot.Jobs.Single(j=>j.JobId==jobId);
            if(action==RecoveryAction.InvalidateLocation)
            {
                var location=snapshot.Locations.Single(l=>l.LocationId==locationId);
                if(await VerifyAsync(BackupRunContext.DataPath(destinationRoot,location.DestinationRelativePath,true),location.Identity,location.ContentKey,ct).ConfigureAwait(false) && location.State==LocationState.Committed)
                    throw new IOException("Bản đích hiện hợp lệ; không vô hiệu theo kết quả kiểm tra cũ.");
                await catalog.AcknowledgeLocationLossAsync(location.LocationId,ct).ConfigureAwait(false);
            }
            else if(action==RecoveryAction.AcknowledgeJob) await catalog.AcknowledgeJobAsync(jobId,ct).ConfigureAwait(false);
            else if(action==RecoveryAction.FinalizePartialManifest)
                return await FinalizePartialAsync(session,catalog,snapshot,job,ct).ConfigureAwait(false);
            else
            {
                var op=snapshot.Operations.Single(o=>o.OperationId==operationId && o.JobId==jobId && o.Resolution=="Pending");
                if(snapshot.Mappings.Any(m=>m.JobId==jobId && m.SourceRelativePath.Equals(op.SourceRelativePath,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("Operation đã có mapping; dùng hoàn tất manifest phần.");
                if(action==RecoveryAction.MarkOrphaned) await catalog.ResolveOperationAsync(op.OperationId,"Orphaned",ct).ConfigureAwait(false);
                else if(action==RecoveryAction.DiscardStaging)
                {
                    var path=StagingPath(op) ?? throw new IOException("Staging path không đúng OperationId.");
                    using(var handle=NativeMethods.OpenStagingForDeletion(path))
                    {
                        var info=NativeMethods.GetInfo(handle,path);
                        if(op.StagingIdentity is null || info.Identity!=op.StagingIdentity || info.NumberOfLinks!=1 || EntryClassifier.Classify((FileAttributes)info.Attributes)!=EntryKind.File)
                            throw new IOException("Không đủ chứng cứ staging thuộc operation; không xóa.");
                        ct.ThrowIfCancellationRequested(); RequireVolume(snapshot,io.ReadRootIdentity(destinationRoot,ct));
                        NativeMethods.DeleteStagingByHandle(handle);
                    }
                    await catalog.ResolveOperationAsync(op.OperationId,"Discarded",ct).ConfigureAwait(false);
                }
                else await RecoverFileAsync(action,session,catalog,snapshot,job,op,ct).ConfigureAwait(false);
            }
            return new RecoveryActionResult(true,null);
        }
        catch(OperationCanceledException) {throw;}
        catch(Exception ex) {return new RecoveryActionResult(false,$"Recovery chưa hoàn tất: {ex.GetType().Name}: {ex.Message}");}
    },ct);

    private async Task RecoverFileAsync(RecoveryAction action,BackupStoreSession session,SqliteBackupCatalog catalog,CatalogSnapshot snapshot,CatalogJob job,JournalOperation op,CancellationToken ct)
    {
        if(action is not (RecoveryAction.AdoptFinal or RecoveryAction.ResumeStaging) || op.ExpectedContentKey is not { } key || op.StagingIdentity is not { } identity || op.OriginalMetadata is null)
            throw new IOException("Journal thiếu key/identity staging/metadata; chỉ có thể giữ và đánh dấu mồ côi.");
        if(BaselineHistory.Latest(snapshot,job.SourceRootId,op.SourceRelativePath)?.MappingId!=op.PreviousMappingId)
            throw new IOException("Baseline đã đổi; không nhận mapping theo phê duyệt cũ.");
        var target=op.FinalRelativePath ?? throw new IOException("Journal thiếu tên cuối.");
        var staged=StagingPath(op) ?? throw new IOException("Staging path khác OperationId.");
        var file=action==RecoveryAction.AdoptFinal ? BackupRunContext.DataPath(destinationRoot,target,true) : staged;
        using var parent=DirectoryReadLease.Acquire(Path.GetDirectoryName(file)!,ct);
        // Copying có thể chứa đủ bytes trong cache nhưng chưa flush. Giữ đúng identity,
        // flush thiết bị và đóng writer trước khi mở lại hash như §8.7.
        using(var flushHandle=NativeMethods.OpenRecoveryReadWrite(file))
        {
            var flushInfo=NativeMethods.GetInfo(flushHandle,file);
            if(flushInfo.Identity!=identity || flushInfo.NumberOfLinks!=1 || EntryClassifier.Classify((FileAttributes)flushInfo.Attributes)!=EntryKind.File)
                throw new IOException("Identity file khác journal; không flush/nhận file thay thế.");
            using var writer=new FileStream(flushHandle,FileAccess.ReadWrite,64*1024,isAsync:true);
            ct.ThrowIfCancellationRequested(); RequireVolume(snapshot,session.DestinationIdentity);
            io.FlushRecoveryToDisk(writer);
        }
        using var handle=NativeMethods.OpenCommitRead(file);
        var info=NativeMethods.GetInfo(handle,file);
        if(info.Identity!=identity || info.NumberOfLinks!=1 || EntryClassifier.Classify((FileAttributes)info.Attributes)!=EntryKind.File)
            throw new IOException("Identity file không khớp staging của OperationId; giữ nguyên file.");
        await using var input=new FileStream(handle,FileAccess.Read,64*1024,isAsync:true);
        if(await new Sha256ContentHasher().ComputeAsync(input,ct).ConfigureAwait(false)!=key) throw new IOException("Hash file không khớp journal; không commit mapping.");
        await catalog.PrepareRecoveryAsync(op.OperationId,ct).ConfigureAwait(false);
        var leases=new List<DirectoryReadLease>();
        try
        {
            if(action==RecoveryAction.ResumeStaging)
            {
                var moved=false;
                for(var attempt=0;attempt<10;attempt++)
                {
                    ct.ThrowIfCancellationRequested(); RequireVolume(snapshot,io.ReadRootIdentity(destinationRoot,ct));
                    var final=BackupRunContext.DataPath(destinationRoot,target,true);
                    EnsureParents(final,leases,ct);
                    await new SqliteOperationJournal(catalog).SetFinalPathAsync(op.OperationId,target,ct).ConfigureAwait(false);
                    try {io.MoveNoReplace(staged,final); moved=true; break;}
                    catch(IOException) when(File.Exists(staged) && Path.Exists(final))
                    {target=ConflictPolicy.CreateVersionPath(op.SourceRelativePath,key,job.CreatedUtc,op.OperationId,attempt+1);}
                }
                if(!moved) throw new IOException("Tên cuối tiếp tục bị chiếm; giữ staging.");
            }
            var finalPath=BackupRunContext.DataPath(destinationRoot,target,true);
            using var finalParent=DirectoryReadLease.Acquire(Path.GetDirectoryName(finalPath)!,ct);
            using var metadata=BackupStoreSession.OpenRegularMetadata(finalPath,mutable:false);
            using var finalHandle=NativeMethods.OpenData(finalPath);
            var committed=NativeMethods.GetInfo(finalHandle,finalPath);
            await using var finalStream=new FileStream(finalHandle,FileAccess.Read,64*1024,isAsync:true);
            if(committed.Identity!=identity || await new Sha256ContentHasher().ComputeAsync(finalStream,ct).ConfigureAwait(false)!=key)
                throw new IOException("Final identity/hash không khớp; giữ file để đối soát.");
            RequireVolume(snapshot,io.ReadRootIdentity(destinationRoot,ct));
            await new SqliteOperationJournal(catalog).TransitionAsync(op.OperationId,OperationState.StagingVerified,OperationState.FileCommitted,ct).ConfigureAwait(false);
            var location=new ContentLocation(Guid.NewGuid(),job.DestinationRootId,key,target,identity,DateTimeOffset.UtcNow,LocationState.Committed);
            var mapping=new SourceMapping(Guid.NewGuid(),job.JobId,job.SourceRootId,op.SourceRelativePath,op.ExpectedIdentity.FileId,key,location.LocationId,op.OriginalMetadata,op.PreviousMappingId);
            await catalog.CommitMappingAsync(location,mapping,op.OperationId,ct).ConfigureAwait(false);
            await catalog.ResolveOperationAsync(op.OperationId,action==RecoveryAction.AdoptFinal ? "Adopted" : "Resumed",ct).ConfigureAwait(false);
        }
        finally {for(var i=leases.Count-1;i>=0;i--) leases[i].Dispose();}
    }

    private async Task<RecoveryActionResult> FinalizePartialAsync(BackupStoreSession session,SqliteBackupCatalog catalog,CatalogSnapshot snapshot,CatalogJob job,CancellationToken ct)
    {
        var mappings=snapshot.Mappings.Where(m=>m.JobId==job.JobId).ToArray();
        var operations=snapshot.Operations.Where(o=>o.JobId==job.JobId).ToArray();
        if(operations.Any(o=>o.Resolution=="Pending" && !mappings.Any(m=>m.SourceRelativePath.Equals(o.SourceRelativePath,StringComparison.OrdinalIgnoreCase))))
            throw new IOException("Còn operation chưa có mapping; đối soát từng mục trước khi xuất manifest phần.");
        var errors=ImmutableArray.CreateBuilder<string>(); errors.Add("Job chưa đầy đủ: chỉ các mapping đã commit và bản đích được xác minh lại mới có trong manifest này.");
        var exported=ImmutableArray.CreateBuilder<ManifestMapping>();
        var held=new List<BaselineFileSession>();
        try
        {
            foreach(var mapping in mappings.OrderBy(m=>m.SourceRelativePath,StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                var location=snapshot.Locations.Single(l=>l.LocationId==mapping.LocationId);
                var proof=await BaselineFileSession.OpenAsync(destinationRoot,location,ct).ConfigureAwait(false); held.Add(proof);
                if(proof.State!=VerificationState.BytesEqual)
                {
                    if(!location.RecoveryAcknowledged) throw new IOException("Thiếu/đổi bản sao cần được xác nhận vô hiệu trước: "+location.DestinationRelativePath);
                    errors.Add(mapping.SourceRelativePath+": bản đích thiếu/khác, không nằm trong manifest phần."); continue;
                }
                exported.Add(new(){MappingId=mapping.MappingId,SourceRelativePath=mapping.SourceRelativePath,SourceIdentity=new(snapshot.Roots.Single(r=>r.RootId==job.SourceRootId).Identity.VolumeId,mapping.SourceFileId),
                    ContentKey=mapping.ContentKey,DestinationRelativePath=location.DestinationRelativePath,Verification=VerificationState.BytesEqual,OriginalMetadata=mapping.OriginalMetadata});
            }
            errors.AddRange(operations.Where(o=>o.ErrorCode is not null).Select(o=>o.SourceRelativePath+": "+o.ErrorCode));
            var manifest=new BackupManifest{SchemaVersion=2,IsPartial=true,PublicationId=Guid.NewGuid(),JobId=job.JobId,PlanId=job.PlanId,PlanDigest=job.PlanDigest,
                SourceRoot=snapshot.Roots.Single(r=>r.RootId==job.SourceRootId),DestinationRoot=snapshot.Roots.Single(r=>r.RootId==job.DestinationRootId),Mode=job.Mode,CreatedUtc=job.CreatedUtc,
                ScanComplete=false,Mappings=exported.ToImmutable(),Errors=errors.ToImmutable(),
                OmittedSourceRelativePaths=operations.Select(o=>o.SourceRelativePath).Concat(mappings.Select(m=>m.SourceRelativePath))
                    .Except(exported.Select(m=>m.SourceRelativePath),StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToImmutableArray()};
            var store=new ManifestStore(session);
            var path=await store.PublishPartialAsync(manifest,ct).ConfigureAwait(false);
            var read=await store.ReadPartialAsync(job.JobId,manifest.PublicationId.Value,ct).ConfigureAwait(false);
            if(JsonSerializer.Serialize(read)!=JsonSerializer.Serialize(manifest)) throw new IOException("Manifest phần đọc lại không khớp.");
            io.Checkpoint("PartialManifestPublished",job.JobId);
            RequireVolume(snapshot,io.ReadRootIdentity(destinationRoot,ct));
            await catalog.RecordPartialPublicationAsync(job.JobId,manifest.PublicationId.Value,ct).ConfigureAwait(false);
            return new(true,null,path);
        }
        finally {for(var i=held.Count-1;i>=0;i--) await held[i].DisposeAsync().ConfigureAwait(false);}
    }

    private void EnsureParents(string final,List<DirectoryReadLease> leases,CancellationToken ct)
    {
        var relative=Path.GetRelativePath(destinationRoot,Path.GetDirectoryName(final)!);
        var current=destinationRoot; if(relative==".") return;
        foreach(var part in relative.Split(Path.DirectorySeparatorChar))
        {
            ct.ThrowIfCancellationRequested(); current=Path.Combine(current,part);
            if(!Path.Exists(current)) NativeMethods.CreateNewDirectory(current);
            leases.Add(DirectoryReadLease.Acquire(current,ct));
        }
    }
}
