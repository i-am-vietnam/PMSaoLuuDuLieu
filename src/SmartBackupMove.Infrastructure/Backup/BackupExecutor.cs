using SmartBackupMove.Core.Models;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Windows;
using SmartBackupMove.Infrastructure.Recovery;

namespace SmartBackupMove.Infrastructure.Backup;

public sealed class BackupExecutor(BackupFileIO? fileIO = null)
{
    private readonly BackupFileIO io = fileIO ?? new();
    public Task<BackupExecutionResult> ExecuteAsync(BackupPlan plan,IProgress<JobProgress>? progress,CancellationToken ct) =>
        Task.Run(()=>ExecuteCoreAsync(plan,progress,ct),ct);

    private async Task<BackupExecutionResult> ExecuteCoreAsync(BackupPlan plan,IProgress<JobProgress>? progress,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(!plan.IsExecutable || plan.Request.Mode!=BackupMode.Backup)
            return new(Guid.Empty,[],false,false,"Kế hoạch không đầy đủ hoặc không ở chế độ Sao lưu.");
        var results=ImmutableArray.CreateBuilder<BackupFileResult>();
        var jobId=Guid.NewGuid();
        var jobCreated=false;
        SqliteBackupCatalog? catalog=null;
        try
        {
            var ordered=OrderActions(plan);
            var guard=await new WindowsPathGuard().ValidateAsync(plan.Request.SourceRoot,plan.Request.DestinationRoot,ct).ConfigureAwait(false);
            if(!guard.IsValid || guard.SourceIdentity!=plan.SourceRootIdentity || guard.DestinationIdentity!=plan.DestinationRootIdentity)
                return new(Guid.Empty,[],false,false,"NeedsRescan: root/VolumeId khác lượt xem trước. "+string.Join("; ",guard.Errors));
            var sourcePath=WindowsPathGuard.Normalize(plan.Request.SourceRoot);
            var destinationPath=WindowsPathGuard.Normalize(plan.Request.DestinationRoot);
            using var sourceLease=DirectoryReadLease.Acquire(sourcePath,ct);
            using var destinationLease=DirectoryReadLease.Acquire(destinationPath,ct);
            if(NativeMethods.GetInfo(sourceLease.RootHandle,sourcePath).Identity!=plan.SourceRootIdentity ||
                NativeMethods.GetInfo(destinationLease.RootHandle,destinationPath).Identity!=plan.DestinationRootIdentity)
                return new(Guid.Empty,[],false,false,"NeedsRescan: root đổi giữa kiểm tra và mở phiên.");
            var recovery=await new RecoveryService(destinationPath).InspectAsync(ct).ConfigureAwait(false);
            if(recovery.RequiresReconciliation || !recovery.VolumeMatches || recovery.Error is not null ||
                recovery.Items.Any(i=>i.BlocksNewJobs&&(i.Kind!=RecoveryKind.MissingLocation || !plan.Baselines.Any(b=>b.Location.LocationId==i.LocationId))))
                return new(Guid.Empty,[],false,false,"Kho cần đối soát trước khi Sao lưu mới. "+recovery.Error);
            if(!BaselinesMatch(plan,await SqliteBackupCatalog.ReadForPreviewAsync(destinationPath,ct).ConfigureAwait(false)))
                return new(Guid.Empty,[],false,false,"NeedsRescan: baseline/catalog đã đổi sau xem trước; cần quét và xác nhận lại.");
            // Chỉ Execute sau xác nhận của UI mới tới factory này. DisposeAsync không chặn UI.
            await using var session=await BackupStoreSession.OpenForBackupAsync(destinationPath,ct).ConfigureAwait(false);
            catalog=await SqliteBackupCatalog.OpenAsync(session,ct).ConfigureAwait(false);
            JournalOperation? runningOperation=null;
            PlannedFileAction? runningAction=null;
            try
            {
            var previous=await catalog.ReadAsync(ct).ConfigureAwait(false);
            if(previous.HasPendingRecovery) return new(Guid.Empty,[],false,false,"Kho còn công việc chưa đối soát; không tạo job mới.");
            if(previous.Jobs.Any(j=>j.PlanId==plan.PlanId)) return new(Guid.Empty,[],false,false,"Kế hoạch đã dùng; cần quét/xác nhận lại.");
            if(!BaselinesMatch(plan,previous))
                return new(Guid.Empty,[],false,false,"NeedsRescan: baseline/catalog đã đổi khi lấy writer.lock; cần quét và xác nhận lại.");
            var source=AcceptedRoot(new CatalogRoot(RootId(plan.SourceRootIdentity),sourcePath,plan.SourceRootIdentity,io.GetCapacity(sourcePath).FileSystem,"Read"));
            var destination=AcceptedRoot(new CatalogRoot(RootId(plan.DestinationRootIdentity),destinationPath,plan.DestinationRootIdentity,io.GetCapacity(destinationPath).FileSystem,"ReadWrite"));
            CatalogRoot AcceptedRoot(CatalogRoot current)
            {
                var saved=previous.Roots.SingleOrDefault(r=>r.RootId==current.RootId);
                return saved is not null && saved.Identity==current.Identity && saved.FileSystem==current.FileSystem &&
                    saved.Capabilities==current.Capabilities && saved.DisplayPath.Equals(current.DisplayPath,StringComparison.OrdinalIgnoreCase)
                    ? saved : current;
            }
            var job=new CatalogJob(jobId,plan.PlanId,plan.PlanDigest,source.RootId,destination.RootId,BackupMode.Backup,OperationState.Planned,true,DateTimeOffset.UtcNow);
            await catalog.CreateJobAsync(source,destination,job,ct).ConfigureAwait(false); jobCreated=true;
            var context=new BackupRunContext(plan,job,source,destination,catalog,session,io,progress,sourceLease,destinationLease);
            context.Locations.AddRange(previous.Locations.Where(l=>l.DestinationRootId==destination.RootId));
            var operations=new Dictionary<Guid,JournalOperation>();
            foreach(var action in ordered)
            {
                var operationId=Guid.NewGuid();
                var operation=new JournalOperation(operationId,jobId,action.Source.RelativePath,action.Kind,OperationState.Planned,
                    action.Kind is ActionKind.CopyNew or ActionKind.KeepBothVersion ? @".smartbackup\staging\"+operationId+".tmp" : null,
                    action.TargetRelativePath,new(action.Source.VolumeId,action.Source.FileId),null)
                {
                    ExpectedContentKey=action.Source.ContentKey,PreviousMappingId=action.PreviousMappingId,
                    OriginalMetadata=System.Text.Json.JsonSerializer.Serialize(new {action.Source.Length,action.Source.LastWriteUtc,action.Source.Attributes})
                };
                await context.Journal.RecordPlannedAsync(operation,ct).ConfigureAwait(false); operations.Add(action.ActionId,operation);
            }
            var committed=new Dictionary<Guid,CommittedBackupFile>();
            var copier=new SafeCopyService(context);
            foreach(var action in ordered)
            {
                var operation=operations[action.ActionId];
                runningOperation=operation; runningAction=action;
                CommittedBackupFile file;
                if(action.DependsOnActionId is { } dependency && (!committed.TryGetValue(dependency,out var primary) || primary.Location is null))
                {
                    await context.Journal.TransitionAsync(operation.OperationId,OperationState.Planned,OperationState.Failed,CancellationToken.None,"DependencyFailed").ConfigureAwait(false);
                    file=new(new(action.ActionId,operation.OperationId,action.Source.RelativePath,action.TargetRelativePath,OperationState.Failed,false,null,"DependencyFailed: bản chính chưa MappingCommitted."),null);
                }
                else if(ct.IsCancellationRequested)
                {
                    await context.Journal.TransitionAsync(operation.OperationId,OperationState.Planned,OperationState.Cancelled,CancellationToken.None,"Cancelled").ConfigureAwait(false);
                    file=new(new(action.ActionId,operation.OperationId,action.Source.RelativePath,action.TargetRelativePath,OperationState.Cancelled,false,null,"Đã hủy trước file này."),null);
                }
                else file=await copier.ProcessAsync(action,operation,action.DependsOnActionId is { } id ? committed[id].Location : null,ct).ConfigureAwait(false);
                committed.Add(action.ActionId,file); results.Add(file.Result);
                // §8.12: ProcessAsync đã thoát mọi handle file trước khi báo kết quả thành công.
                context.Report(file.Result.State==OperationState.MappingCommitted ? "Đã commit mapping" : "File chưa sao lưu",action.Source.RelativePath,complete:true);
                runningOperation=null; runningAction=null;
            }
            try
            {
            var snapshot=await catalog.ReadAsync(CancellationToken.None).ConfigureAwait(false);
            var errors=results.Where(r=>r.Error is not null).Select(r=>r.SourceRelativePath+": "+r.Error).ToImmutableArray();
            var locations=snapshot.Locations.ToDictionary(l=>l.LocationId);
            var manifest=new BackupManifest
            {
                SchemaVersion=1,JobId=jobId,PlanId=plan.PlanId,PlanDigest=plan.PlanDigest,SourceRoot=source,DestinationRoot=destination,
                Mode=BackupMode.Backup,CreatedUtc=job.CreatedUtc,ScanComplete=plan.ScanComplete,Errors=errors,
                Mappings=snapshot.Mappings.Where(m=>m.JobId==jobId).OrderBy(m=>m.SourceRelativePath,StringComparer.Ordinal).Select(m=>new ManifestMapping
                {
                    MappingId=m.MappingId,SourceRelativePath=m.SourceRelativePath,SourceIdentity=new(source.Identity.VolumeId,m.SourceFileId),
                    ContentKey=m.ContentKey,DestinationRelativePath=locations[m.LocationId].DestinationRelativePath,Verification=VerificationState.BytesEqual,OriginalMetadata=m.OriginalMetadata
                }).ToImmutableArray()
            };
            if(errors.IsEmpty && !ct.IsCancellationRequested)
            {
                await catalog.PublishJobManifestAsync(manifest,ct).ConfigureAwait(false);
                return new(jobId,results.ToImmutable(),true,true,null);
            }
            if(!ct.IsCancellationRequested)
            {
                var store=new ManifestStore(session);
                await store.PublishAsync(manifest,ct).ConfigureAwait(false);
                _=await store.ReadAsync(jobId,ct).ConfigureAwait(false);
            }
            var failedState=ct.IsCancellationRequested ? OperationState.Cancelled : results.Any(r=>r.State==OperationState.NeedsRecovery) ? OperationState.NeedsRecovery :
                results.Any(r=>r.State==OperationState.Conflict) ? OperationState.Conflict : results.Any(r=>r.State==OperationState.NeedsRescan) ? OperationState.NeedsRescan : OperationState.Failed;
            await catalog.MarkJobIncompleteAsync(jobId,failedState,CancellationToken.None).ConfigureAwait(false);
            return new(jobId,results.ToImmutable(),false,false,string.Join("; ",errors));
            }
            catch(Exception finalizationError)
            {
                var message="Manifest/job chưa hoàn tất: "+finalizationError.Message;
                try {await catalog.MarkJobIncompleteAsync(jobId,ct.IsCancellationRequested ? OperationState.Cancelled : OperationState.NeedsRecovery,CancellationToken.None).ConfigureAwait(false);}
                catch(Exception stateError)
                {message+=" | Không ghi được trạng thái job: "+stateError.Message;}
                return new(jobId,results.ToImmutable(),false,false,message);
            }
            }
            catch(Exception unexpected)
            {
                var message=$"Lỗi thực thi {unexpected.GetType().Name}: {unexpected.Message}";
                var failedState=OperationState.NeedsRecovery;
                if(jobCreated)
                {
                    try
                    {
                        var snapshot=await catalog.ReadAsync(CancellationToken.None).ConfigureAwait(false);
                        var current=snapshot.Operations.SingleOrDefault(o=>o.OperationId==runningOperation?.OperationId);
                        failedState=current is {State:OperationState.Planned} && !snapshot.Mappings.Any(m=>m.JobId==jobId)
                            ? OperationState.Failed : OperationState.NeedsRecovery;
                        if(current is not null)
                        {
                            await new SqliteOperationJournal(catalog).TransitionAsync(current.OperationId,current.State,failedState,CancellationToken.None,message).ConfigureAwait(false);
                            var prior=results.FirstOrDefault(r=>r.OperationId==current.OperationId);
                            if(prior is not null) results.Remove(prior);
                            results.Add(new(runningAction!.ActionId,current.OperationId,current.SourceRelativePath,current.FinalRelativePath,failedState,false,prior?.MappingId,message));
                        }
                        foreach(var pending in snapshot.Operations.Where(o=>o.JobId==jobId && o.State==OperationState.Planned && o.OperationId!=current?.OperationId))
                            await new SqliteOperationJournal(catalog).TransitionAsync(pending.OperationId,pending.State,OperationState.Failed,CancellationToken.None,"Aborted: "+message).ConfigureAwait(false);
                    }
                    catch(Exception stateError) {message+=$" | Không ghi được operation: {stateError.GetType().Name}: {stateError.Message}";}
                    try {await catalog.MarkJobIncompleteAsync(jobId,failedState,CancellationToken.None).ConfigureAwait(false);}
                    catch(Exception stateError) {message+=$" | Không ghi được job: {stateError.GetType().Name}: {stateError.Message}";}
                }
                return new(jobCreated ? jobId : Guid.Empty,results.ToImmutable(),false,false,message);
            }
        }
        catch(Exception ex)
        {
            // Session đã DisposeAsync trước khi vào catch ngoài scope; ghi job được thực hiện trong scope ở nhánh bình thường.
            // Khi lỗi finalization, trạng thái MappingCommitted vẫn chưa phải job hoàn tất: ManifestDurable còn 0.
            var message=$"{ex.GetType().Name}: {ex.Message}";
            if(jobCreated && catalog is not null) message="Job chưa hoàn tất; ManifestDurable chưa được cấp. "+message;
            return new(jobCreated ? jobId : Guid.Empty,results.ToImmutable(),false,false,message);
        }
    }

    private static bool BaselinesMatch(BackupPlan plan,CatalogSnapshot? snapshot)
    {
        var root=snapshot?.Roots.SingleOrDefault(r=>r.Identity==plan.SourceRootIdentity);
        foreach(var action in plan.Actions)
        {
            var latest=root is null ? null : BaselineHistory.Latest(snapshot!,root.RootId,action.Source.RelativePath);
            var approved=plan.Baselines.SingleOrDefault(b=>b.Mapping.MappingId==action.PreviousMappingId);
            if(latest?.MappingId!=action.PreviousMappingId ||
                (latest is not null && (approved?.Mapping!=latest || approved.Location!=snapshot!.Locations.Single(l=>l.LocationId==latest.LocationId)))) return false;
        }
        return true;
    }

    private static PlannedFileAction[] OrderActions(BackupPlan plan)
    {
        if(plan.PlanId==Guid.Empty || plan.Actions.IsDefault || plan.Actions.Select(a=>a.ActionId).Distinct().Count()!=plan.Actions.Length)
            throw new ArgumentException("Kế hoạch có action ID rỗng/trùng hoặc thiếu danh sách.");
        _=new ContentKey(0,plan.PlanDigest);
        var pending=plan.Actions.ToList(); var ordered=new List<PlannedFileAction>(); var visited=new HashSet<Guid>();
        foreach(var action in pending)
        {
            if(action.ActionId==Guid.Empty || action.Source.ContentKey is null) throw new ArgumentException("Action thiếu identity/hash.");
            _=ConflictPolicy.NormalizeRelativePath(action.Source.RelativePath);
            if(action.TargetRelativePath is { } target) _=SqliteBackupCatalog.ValidateDestinationPath(target);
            if(action.Kind==ActionKind.ReusePlanned && action.DependsOnActionId is null) throw new ArgumentException("ReusePlanned thiếu dependency.");
        }
        while(pending.Count>0)
        {
            var ready=pending.FirstOrDefault(a=>a.DependsOnActionId is null || visited.Contains(a.DependsOnActionId.Value));
            if(ready is null) throw new ArgumentException("Dependency thiếu hoặc có vòng lặp; cần quét lại.");
            ordered.Add(ready); visited.Add(ready.ActionId); pending.Remove(ready);
        }
        return ordered.ToArray();
    }
    private static Guid RootId(FileIdentity identity) => new(SHA256.HashData(Encoding.UTF8.GetBytes(identity.VolumeId+":"+identity.FileId)).AsSpan(0,16));
}
