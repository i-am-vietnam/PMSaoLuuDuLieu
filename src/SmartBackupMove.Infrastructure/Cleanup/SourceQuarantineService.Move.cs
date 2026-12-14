using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Windows;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.FileSystem;
namespace SmartBackupMove.Infrastructure.Cleanup;
public sealed partial class SourceQuarantineService
{
    private bool NativeTestEvidence {get;init;}
    // Chỉ assembly test friend được dùng. Mọi kiểm tra native thực tế vẫn bắt buộc.
    internal SourceQuarantineService(bool nativeTestEvidence,BackupFileIO? io=null):this(io) {NativeTestEvidence=nativeTestEvidence;}
    public Task<StableFileSession> VerifyAsync(CleanupRequest request,CancellationToken ct) => Task.Run(async ()=>
    {
        if(!MoveFeatures.MoveFeatureVerified&&!NativeTestEvidence) throw new InvalidOperationException("Move đang khóa: chưa có bằng chứng native hai volume.");
        if(request.Mode!=BackupMode.Move||!request.CurrentPlanApproved||!request.FileListConfirmed||request.ConfirmedUtc==default||request.ConfirmedUtc.Offset!=TimeSpan.Zero||request.ConfirmedUtc>DateTimeOffset.UtcNow||DateTimeOffset.UtcNow-request.ConfirmedUtc>TimeSpan.FromMinutes(15))
            throw new IOException("Thiếu xác nhận Move hiện hành/danh sách cụ thể; duyệt lại.");
        var session=new StableFileSession {Request=request,Owner=this};
        try
        {
            var recovery=await new Recovery.RecoveryService(request.DestinationRoot).InspectAsync(ct).ConfigureAwait(false);
            if(recovery.BlocksBackup) throw new IOException("Kho cần đối soát trước Move: "+recovery.Error);
            var read=await SqliteBackupCatalog.ReadForInspectionAsync(request.DestinationRoot,ct).ConfigureAwait(false)??throw new IOException("Không có catalog.");
            var job=read.Jobs.Single(j=>j.JobId==request.JobId);
            var destination=read.Roots.Single(r=>r.RootId==job.DestinationRootId);
            session.Store=await BackupStoreSession.OpenForRecoveryAsync(request.DestinationRoot,destination.Identity,ct).ConfigureAwait(false);
            session.Catalog=await SqliteBackupCatalog.OpenAsync(session.Store,ct).ConfigureAwait(false);
            var snapshot=await session.Catalog.ReadAsync(ct).ConfigureAwait(false);job=snapshot.Jobs.Single(j=>j.JobId==request.JobId);
            if(!job.ManifestDurable||!job.ScanComplete||job.Status!=OperationState.BackupVerified||job.PartialManifestId is not null||snapshot.HasPendingRecovery||job.PlanDigest!=request.PlanDigest)
                throw new IOException("Job/manifest chưa đầy đủ, có recovery chờ cần đối soát hoặc kế hoạch đã đổi.");
            var mapping=snapshot.Mappings.Single(m=>m.MappingId==request.MappingId&&m.JobId==job.JobId);
            if(BaselineHistory.Latest(snapshot,mapping.SourceRootId,mapping.SourceRelativePath)?.MappingId!=mapping.MappingId||snapshot.CleanupOperations.Any(c=>c.MappingId==mapping.MappingId&&c.State!=OperationState.SourceRestored)) throw new IOException("Mapping đã cũ hoặc đã có cleanup; cần duyệt lại.");
            var manifest=await new ManifestStore(session.Store).ReadAsync(job.JobId,ct).ConfigureAwait(false);
            var source=snapshot.Roots.Single(r=>r.RootId==job.SourceRootId);
            if(manifest.SchemaVersion!=1||manifest.IsPartial||!manifest.ScanComplete||!manifest.Errors.IsEmpty||manifest.JobId!=job.JobId||manifest.PlanDigest!=request.PlanDigest||manifest.SourceRoot!=source||manifest.DestinationRoot!=destination) throw new IOException("Manifest đầy đủ không khớp catalog.");
            var proof=manifest.Mappings.Single(m=>m.MappingId==mapping.MappingId);
            var location=snapshot.Locations.Single(l=>l.LocationId==mapping.LocationId);
            var identity=new FileIdentity(source.Identity.VolumeId,mapping.SourceFileId);
            if(proof.ContentKey!=mapping.ContentKey||proof.SourceIdentity!=identity||proof.SourceRelativePath!=mapping.SourceRelativePath||proof.DestinationRelativePath!=location.DestinationRelativePath||location.State!=LocationState.Committed||location.Identity.VolumeId!=destination.Identity.VolumeId||location.DestinationRootId!=destination.RootId) throw new IOException("Mapping/manifest/location không khớp.");
            var rootLease=DirectoryReadLease.Acquire(source.DisplayPath,ct);session.Resources.Add(rootLease);
            if(NativeMethods.GetInfo(rootLease.RootHandle,source.DisplayPath).Identity!=source.Identity||source.Identity.VolumeId==destination.Identity.VolumeId||identity==location.Identity)
                throw new IOException("Root identity đã đổi hoặc cùng volume/file; giữ nguồn.");
            if(!new DriveInfo(Path.GetPathRoot(source.DisplayPath)!).DriveFormat.Equals("NTFS",StringComparison.OrdinalIgnoreCase)||!new DriveInfo(Path.GetPathRoot(request.DestinationRoot)!).DriveFormat.Equals("NTFS",StringComparison.OrdinalIgnoreCase)) throw new IOException("Move chỉ hỗ trợ hai volume NTFS.");
            var guard=await new WindowsPathGuard().ValidateAsync(source.DisplayPath,request.DestinationRoot,ct).ConfigureAwait(false);
            if(!guard.IsValid) throw new IOException("Nguồn/đích không qua được path guard.");
            var sourcePath=BackupRunContext.DataPath(source.DisplayPath,mapping.SourceRelativePath,false);
            var destinationPath=BackupRunContext.DataPath(request.DestinationRoot,location.DestinationRelativePath,true);
            session.Resources.Add(DirectoryReadLease.Acquire(Path.GetDirectoryName(sourcePath)!,ct));
            session.Resources.Add(DirectoryReadLease.Acquire(Path.GetDirectoryName(destinationPath)!,ct));
            if(EntryClassifier.Classify(File.GetAttributes(sourcePath))!=EntryKind.File||EntryClassifier.Classify(File.GetAttributes(destinationPath))!=EntryKind.File) throw new IOException("Cloud/reparse/thư mục không được mở dữ liệu để Move.");
            session.Source=new FileStream(NativeMethods.OpenMoveSource(sourcePath),FileAccess.Read,65536,true);session.Resources.Add(session.Source);
            session.Destination=new FileStream(NativeMethods.OpenData(destinationPath),FileAccess.Read,65536,true);session.Resources.Add(session.Destination);
            await VerifyHandleAsync(session.Source,sourcePath,identity,mapping.ContentKey,ct).ConfigureAwait(false);
            await VerifyHandleAsync(session.Destination,destinationPath,location.Identity,mapping.ContentKey,ct).ConfigureAwait(false);
            var left=new byte[65536];var right=new byte[65536];
            while(true)
            {
                var a=await session.Source.ReadAsync(left,ct).ConfigureAwait(false);
                var b=await session.Destination.ReadAtLeastAsync(right.AsMemory(0,a),a,false,ct).ConfigureAwait(false);
                if(a!=b||!left.AsSpan(0,a).SequenceEqual(right.AsSpan(0,b))) throw new IOException("Đối chiếu bytes khác nhau; giữ nguồn.");
                if(a==0) {if(session.Destination.Position!=mapping.ContentKey.Length) throw new IOException("Độ dài đích thay đổi.");break;}
            }
            var q=WindowsPathGuard.Normalize(request.QuarantineRoot);
            if(WindowsPathGuard.IsWithin(q,source.DisplayPath)||WindowsPathGuard.IsWithin(source.DisplayPath,q)||WindowsPathGuard.IsWithin(q,request.DestinationRoot)||WindowsPathGuard.IsWithin(request.DestinationRoot,q)) throw new IOException("Quarantine phải ngoài cả hai cây nguồn/đích.");
            session.Resources.Add(QuarantineLease.Open(q,session.Store.Owner.StoreId,source.Identity,true,ct));
            var id=Guid.NewGuid();var opDirectory=Path.Combine(q,id.ToString());NativeMethods.CreateNewDirectory(opDirectory);
            session.Resources.Add(DirectoryReadLease.Acquire(opDirectory,ct));
            var target=Path.Combine(opDirectory,"content");if(Path.Exists(target)) throw new IOException("Quarantine target đã có.");
            session.Operation=new(id,mapping.MappingId,mapping.SourceRelativePath,target,identity,OperationState.CleanupIntent,request.ConfirmedUtc,DateTimeOffset.UtcNow);
            // Các giá trị true dưới đây chỉ được đạt sau chuỗi kiểm chứng native ở trên.
            session.Evidence=new CleanupContext
            {
                MappingId=mapping.MappingId,Mode=request.Mode,MoveFeatureVerified=MoveFeatures.MoveFeatureVerified||NativeTestEvidence,
                ManifestIsFull=true,SourceHasSingleLink=true,SourceHasNoAlternateStreams=true,SourceNotEncrypted=true,SourceNotCloudOrReparse=true,
                ScanComplete=job.ScanComplete,CurrentPlanApproved=request.CurrentPlanApproved,ManifestDurable=job.ManifestDurable,RecoveryReconciled=true,FileListConfirmed=request.FileListConfirmed,
                MappingCommitted=true,MappingHasTargetAndContentKey=true,DestinationExistsAndReadable=true,DestinationWithinExpectedRootAndVolume=true,
                SourceIdentityAndContentMatch=true,DistinctFileIdentities=true,DifferentVolumes=true,TestedNtfsVolumes=true,SourceMetadataSupported=true,
                StableHandlesHeld=true,FreshBytesAndHashMatch=true,QuarantineIdentityValid=true,QuarantineOnSourceVolume=true,QuarantineOutsideDestination=true,QuarantineTargetAvailable=true
            };
            ct.ThrowIfCancellationRequested();return session;
        }
        catch {await session.DisposeAsync().ConfigureAwait(false);throw;}
    },ct);

    public Task<CleanupResult> MoveAsync(StableFileSession session,VerificationToken token,CancellationToken ct) => Task.Run(async ()=>
    {
        await session.Gate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        var intent=false;
        try
        {
            if(!ReferenceEquals(session.Owner,this)||!ReferenceEquals(token,session.Token)||!session.Alive) throw new IOException("Phiên/token không thuộc dịch vụ hoặc đã đóng.");
            token.Consume(session);ct.ThrowIfCancellationRequested();
            if(DateTimeOffset.UtcNow-session.Request.ConfirmedUtc>TimeSpan.FromMinutes(15)) throw new IOException("Xác nhận đã hết hạn; cần đóng phiên và xác nhận lại.");
            // CleanupEligible chỉ được cấp tại đây, sau chứng cứ handle còn sống; journal công khai không tự cấp quyền.
            var db=session.Catalog.Database;
            await db.RunAsync(()=>
            {
                using var tx=db.Connection.BeginTransaction();
                if(db.Execute("UPDATE Operations SET State='CleanupEligible' WHERE OperationId=(SELECT OperationId FROM SourceMappings WHERE MappingId=$mapping) AND State IN ('MappingCommitted','SourceRestored','CleanupEligible');",tx,("$mapping",session.Operation.MappingId))!=1) throw new IOException("Mapping operation đã đổi trạng thái.");
                ct.ThrowIfCancellationRequested();tx.Commit();return true;
            },ct).ConfigureAwait(false);
            var journal=new SqliteOperationJournal(session.Catalog);
            await journal.RecordCleanupIntentAsync(session.Operation,ct).ConfigureAwait(false);intent=true;
            io.Checkpoint("CleanupAfterIntent",session.Operation.OperationId);
            var decision=CleanupPolicy.Evaluate(session.Evidence with {JournalIntentDurable=true,CancellationNotRequested=!ct.IsCancellationRequested});
            if(!decision.Eligible) throw new IOException(string.Join("; ",decision.Reasons));
            ct.ThrowIfCancellationRequested();
            NativeMethods.RenameByHandle(session.Source.SafeFileHandle,session.Operation.QuarantinePath);
            io.Checkpoint("CleanupAfterRename",session.Operation.OperationId);
            if(!Path.GetFullPath(NativeMethods.GetFinalPath(session.Source.SafeFileHandle,session.Operation.QuarantinePath)).Equals(session.Operation.QuarantinePath,StringComparison.OrdinalIgnoreCase)) throw new IOException("Final path sau Move không đúng.");
            await journal.TransitionCleanupAsync(session.Operation.OperationId,OperationState.CleanupIntent,OperationState.SourceQuarantined,CancellationToken.None).ConfigureAwait(false);
            return new CleanupResult(true,session.Operation.OperationId,session.Operation.QuarantinePath,null);
        }
        catch(Exception ex)
        {
            if(intent) {try {await CleanupJournal.ErrorAsync(session.Catalog,session.Operation.OperationId,ex).ConfigureAwait(false);} catch(Exception journalError) {return new CleanupResult(false,session.Operation.OperationId,session.Operation.QuarantinePath,$"{ex.GetType().Name}: {ex.Message}; journal: {journalError.Message}");}}
            return new CleanupResult(false,session.Operation?.OperationId??Guid.Empty,session.Operation?.QuarantinePath,$"Move chưa hoàn tất; giữ/đối soát nguồn: {ex.GetType().Name}: {ex.Message}");
        }
        finally {session.Gate.Release();}
    },CancellationToken.None);
}
