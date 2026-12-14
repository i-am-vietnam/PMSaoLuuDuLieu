using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Windows;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.FileSystem;

namespace SmartBackupMove.Infrastructure.Cleanup;

public sealed partial class SourceQuarantineService
{
    private readonly BackupFileIO io;
    public SourceQuarantineService(BackupFileIO? io=null) {this.io=io??new();}
    public Task<CleanupResult> UndoAsync(string destinationRoot,Guid operationId,string? alternativeRelativePath,CancellationToken ct) => Task.Run(async ()=>
    {
        SqliteBackupCatalog? catalog=null;
        BackupStoreSession? store=null;
        try
        {
            var before=await SqliteBackupCatalog.ReadForInspectionAsync(destinationRoot,ct).ConfigureAwait(false)??throw new IOException("Thiếu catalog.");
            var operation=before.CleanupOperations.Single(c=>c.OperationId==operationId);
            var mapping=before.Mappings.Single(m=>m.MappingId==operation.MappingId);
            var job=before.Jobs.Single(j=>j.JobId==mapping.JobId);
            var destination=before.Roots.Single(r=>r.RootId==job.DestinationRootId);
            store=await BackupStoreSession.OpenForRecoveryAsync(destinationRoot,destination.Identity,ct).ConfigureAwait(false);
            catalog=await SqliteBackupCatalog.OpenAsync(store,ct).ConfigureAwait(false);
            var current=await catalog.ReadAsync(ct).ConfigureAwait(false);
            operation=current.CleanupOperations.Single(c=>c.OperationId==operationId);
            if(operation.State is not (OperationState.CleanupIntent or OperationState.SourceQuarantined or OperationState.UndoIntent)) throw new IOException("Không có hoàn tác đang chờ.");
            var root=current.Roots.Single(r=>r.RootId==mapping.SourceRootId);
            if(operation.OriginalRelativePath!=mapping.SourceRelativePath||operation.SourceIdentity!=new FileIdentity(root.Identity.VolumeId,mapping.SourceFileId)) throw new IOException("Cleanup identity/path không khớp mapping.");
            using var sourceLease=DirectoryReadLease.Acquire(root.DisplayPath,ct);
            if(NativeMethods.GetInfo(sourceLease.RootHandle,root.DisplayPath).Identity!=root.Identity) throw new IOException("Source root đã đổi identity.");
            using var quarantine=QuarantineLease.Open(QuarantineLease.RootFor(operation),store.Owner.StoreId,root.Identity,false,ct);
            using var qParent=DirectoryReadLease.Acquire(Path.GetDirectoryName(operation.QuarantinePath)!,ct);
            var relative=operation.State==OperationState.UndoIntent ? operation.UndoRelativePath??throw new IOException("UndoIntent thiếu đường dẫn.") : alternativeRelativePath??operation.OriginalRelativePath;
            relative=ConflictPolicy.NormalizeRelativePath(relative);
            if(relative.Split(Path.DirectorySeparatorChar).Any(p=>p.Equals(".smartbackup",StringComparison.OrdinalIgnoreCase))) throw new IOException("Không hoàn tác vào vùng quản lý .smartbackup.");
            if(operation.State==OperationState.UndoIntent&&alternativeRelativePath is not null&&!relative.Equals(ConflictPolicy.NormalizeRelativePath(alternativeRelativePath),StringComparison.OrdinalIgnoreCase)) throw new IOException("Không đổi đích của UndoIntent đang chờ.");
            var target=BackupRunContext.DataPath(root.DisplayPath,relative,false);
            var parent=Path.GetDirectoryName(target)!;
            // Chỉ tạo cha dưới root đang giữ lease, không đi qua reparse ở bất cứ bước nào.
            var leases=new List<DirectoryReadLease>();
            try
            {
                var cursor=root.DisplayPath;
                foreach(var part in Path.GetRelativePath(cursor,parent).Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries))
                {
                    if(part==".") continue;cursor=Path.Combine(cursor,part);
                    if(!Path.Exists(cursor)) NativeMethods.CreateNewDirectory(cursor);
                    leases.Add(DirectoryReadLease.Acquire(cursor,ct));
                }
                if((operation.State==OperationState.UndoIntent||operation.State==OperationState.CleanupIntent&&relative==operation.OriginalRelativePath)&&EntryExists(target))
                {
                    using var originalHandle=NativeMethods.OpenData(target);
                    if(NativeMethods.GetInfo(originalHandle,target).Identity==operation.SourceIdentity)
                    {
                        await using var originalStream=new FileStream(originalHandle,FileAccess.Read,65536,true);
                        await VerifyHandleAsync(originalStream,target,operation.SourceIdentity,mapping.ContentKey,ct).ConfigureAwait(false);
                        if(EntryExists(operation.QuarantinePath))
                        {
                            using var other=NativeMethods.OpenData(operation.QuarantinePath);
                            if(NativeMethods.GetInfo(other,operation.QuarantinePath).Identity==operation.SourceIdentity) throw new IOException("Cả hai đường dẫn cùng identity; dừng kiểm tra, không suy đoán.");
                        }
                        if(operation.State==OperationState.CleanupIntent) await CleanupJournal.SetUndoAsync(catalog,operation,relative,false,ct).ConfigureAwait(false);
                        await CleanupJournal.SetUndoAsync(catalog,operation,relative,true,ct).ConfigureAwait(false);
                        return new CleanupResult(true,operationId,null,null);
                    }
                }
                if(!EntryExists(operation.QuarantinePath))
                {
                    if(operation.State is not (OperationState.UndoIntent or OperationState.CleanupIntent)||operation.State==OperationState.CleanupIntent&&relative!=operation.OriginalRelativePath) throw new IOException("Không có file quarantine; không suy đoán hoàn tác.");
                    await VerifyOwnedAsync(target,operation.SourceIdentity,mapping.ContentKey,ct).ConfigureAwait(false);
                    if(operation.State==OperationState.CleanupIntent) await CleanupJournal.SetUndoAsync(catalog,operation,relative,false,ct).ConfigureAwait(false);
                    await CleanupJournal.SetUndoAsync(catalog,operation,relative,true,ct).ConfigureAwait(false);
                    return new CleanupResult(true,operationId,null,null);
                }
                if(EntryExists(target)) throw new IOException("Đường dẫn nguồn đã có file/thư mục; không ghi đè. Chọn đường dẫn khác.");
                using var handle=NativeMethods.OpenMoveSource(operation.QuarantinePath);
                await using var stream=new FileStream(handle,FileAccess.Read,65536,true);
                await VerifyHandleAsync(stream,operation.QuarantinePath,operation.SourceIdentity,mapping.ContentKey,ct).ConfigureAwait(false);
                await CleanupJournal.SetUndoAsync(catalog,operation,relative,false,ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();NativeMethods.RenameByHandle(handle,target);
                io.Checkpoint("UndoAfterRename",operationId);
                if(!Path.GetFullPath(NativeMethods.GetFinalPath(handle,target)).Equals(Path.GetFullPath(target),StringComparison.OrdinalIgnoreCase)) throw new IOException("Final path sau hoàn tác không đúng.");
                await CleanupJournal.SetUndoAsync(catalog,operation,relative,true,CancellationToken.None).ConfigureAwait(false);
                return new CleanupResult(true,operationId,null,null);
            }
            finally {for(var i=leases.Count-1;i>=0;i--) leases[i].Dispose();}
        }
        catch(Exception ex)
        {
            if(catalog is not null)
            {
                try {await CleanupJournal.ErrorAsync(catalog,operationId,ex).ConfigureAwait(false);}
                catch(Exception journalError) {return new CleanupResult(false,operationId,null,$"{ex.GetType().Name}: {ex.Message}; journal: {journalError.Message}");}
            }
            return new CleanupResult(false,operationId,null,$"Hoàn tác chưa hoàn tất: {ex.GetType().Name}: {ex.Message}");
        }
        finally {if(store is not null) await store.DisposeAsync().ConfigureAwait(false);}
    },CancellationToken.None);
    internal static bool EntryExists(string path)
    {
        try {_=File.GetAttributes(path);return true;}
        catch(FileNotFoundException) {return false;}
        catch(DirectoryNotFoundException) {return false;}
    }
    internal static async Task VerifyOwnedAsync(string path,FileIdentity identity,ContentKey key,CancellationToken ct)
    {
        using var parent=DirectoryReadLease.Acquire(Path.GetDirectoryName(path)!,ct);
        using var handle=NativeMethods.OpenData(path);await using var stream=new FileStream(handle,FileAccess.Read,65536,true);
        await VerifyHandleAsync(stream,path,identity,key,ct).ConfigureAwait(false);
    }
    internal static async Task VerifyHandleAsync(FileStream stream,string path,FileIdentity identity,ContentKey key,CancellationToken ct)
    {
        var info=NativeMethods.GetInfo(stream.SafeFileHandle,path);
        if(info.Identity!=identity||info.NumberOfLinks!=1||EntryClassifier.Classify((FileAttributes)info.Attributes)!=EntryKind.File||((FileAttributes)info.Attributes&FileAttributes.Encrypted)!=0||NativeMethods.HasAlternateDataStreams(path)) throw new IOException("Identity/metadata file không được hỗ trợ.");
        if(!Path.GetFullPath(NativeMethods.GetFinalPath(stream.SafeFileHandle,path)).Equals(Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase)) throw new IOException("Final path không đúng.");
        stream.Position=0;var actual=await new Sha256ContentHasher().ComputeAsync(stream,ct).ConfigureAwait(false);
        if(actual!=key) throw new IOException("Bytes/hash khác mapping; giữ nguyên file.");
        stream.Position=0;
    }
}
