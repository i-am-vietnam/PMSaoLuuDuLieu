using System.Buffers;
using System.Collections.Immutable;
using System.Text.Json;
using System.Security.Cryptography;
using System.Collections.Concurrent;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.Restore;

public sealed class RestoreService(BackupFileIO? fileIO=null)
{
    private readonly BackupFileIO io=fileIO??new();
    private sealed record OwnedStaging(string Root,FileIdentity RootIdentity,FileIdentity SourceRoot,FileIdentity StoreRoot);
    // Quyền dọn chỉ gắn với object do lần restore này cấp; deserialize/with/new cùng
    // đường dẫn và identity không tạo được quyền. Không lưu quyền này xuống catalog.
    private readonly ConcurrentDictionary<RestoreStagingFile,OwnedStaging> ownedStaging=new(ReferenceEqualityComparer.Instance);
    public Task<ImmutableArray<RestoreStagingCleanupResult>> CleanupStagingAsync(IEnumerable<RestoreStagingFile> selected,CancellationToken ct)
        => Task.Run(()=>
        {
            var results=ImmutableArray.CreateBuilder<RestoreStagingCleanupResult>();
            foreach(var file in selected)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if(!ownedStaging.TryGetValue(file,out var owner)) throw new IOException("Không có bằng chứng staging của phiên khôi phục hiện tại.");
                    if(Path.GetDirectoryName(file.Path)!=owner.Root || !file.Path.EndsWith(".restore.tmp",StringComparison.Ordinal))
                        throw new IOException("Đường dẫn không thuộc staging đã tạo.");
                    using var root=DirectoryReadLease.Acquire(owner.Root,ct);
                    if(NativeMethods.GetInfo(root.RootHandle,owner.Root).Identity!=owner.RootIdentity || root.ContainsIdentity(owner.SourceRoot) || root.ContainsIdentity(owner.StoreRoot))
                        throw new IOException("Root staging đã đổi identity hoặc trỏ nguồn/kho.");
                    using var handle=NativeMethods.OpenStagingForDeletion(file.Path);
                    var info=NativeMethods.GetInfo(handle,file.Path);
                    if(info.Identity!=file.Identity || info.NumberOfLinks!=1 || EntryClassifier.Classify((FileAttributes)info.Attributes)!=EntryKind.File)
                        throw new IOException("Staging đã bị thay identity hoặc là file đặc biệt; giữ nguyên.");
                    ct.ThrowIfCancellationRequested();
                    NativeMethods.DeleteStagingByHandle(handle);
                    ownedStaging.TryRemove(file,out _);
                    results.Add(new(file.Path,true,null));
                }
                catch(OperationCanceledException) {throw;}
                catch(Exception ex) {results.Add(new(file.Path,false,$"{ex.GetType().Name}: {ex.Message}"));}
            }
            return results.ToImmutable();
        },ct);
    public Task<RestorePreview> PreviewAsync(RestoreRequest request,CancellationToken ct) => PreviewCoreAsync(request,true,ct);
    private Task<RestorePreview> PreviewCoreAsync(RestoreRequest request,bool verifyContent,CancellationToken ct) => Task.Run(async ()=>
    {
        var warnings=ImmutableArray.CreateBuilder<string>();
        try
        {
            var manifest=await ManifestStore.ReadFileAsync(request.ManifestPath,ct).ConfigureAwait(false);
            if(request.JobId is { } job && job!=manifest.JobId) throw new IOException("JobId không khớp manifest đã chọn.");
            using var destination=DirectoryReadLease.Acquire(manifest.DestinationRoot.DisplayPath,ct);
            RequireDestination(manifest,destination);
            using var restore=await GuardRootAsync(request.RestoreRoot,manifest,ct,requireEmpty:false).ConfigureAwait(false);
            var errors=ImmutableArray.CreateBuilder<string>();
            if(Directory.Exists(request.RestoreRoot)&&Directory.EnumerateFileSystemEntries(request.RestoreRoot).Any())
                errors.Add("Restore root phải trống; các tên đang có được giữ nguyên, không cho thực thi.");
            var needsReconciliation=!File.Exists(Path.Combine(manifest.DestinationRoot.DisplayPath,".smartbackup","catalog.db"));
            foreach(var sidecar in new[]{"catalog.db-wal","catalog.db-journal"})
            {
                var path=Path.Combine(manifest.DestinationRoot.DisplayPath,".smartbackup",sidecar);
                if(File.Exists(path)&&new FileInfo(path).Length>0) needsReconciliation=true;
            }
            var incomplete=manifest.IsPartial || !manifest.ScanComplete || !manifest.Errors.IsEmpty;
            CatalogSnapshot? catalog=null;
            // Tư vấn trạng thái, không là điều kiện restore. Khi WAL đã báo cần đối soát,
            // manifest mới tự chứa đủ thông tin nên không mở SQLite trong kho.
            if(!needsReconciliation || incomplete&&manifest.OmittedSourceRelativePaths is null)
            {
                try
                {
                    catalog=await SqliteBackupCatalog.ReadForInspectionAsync(manifest.DestinationRoot.DisplayPath,ct).ConfigureAwait(false);
                    if(catalog is null||catalog.HasPendingRecovery) needsReconciliation=true;
                }
                catch(OperationCanceledException) {throw;}
                catch(Exception ex) {needsReconciliation=true;warnings.Add("Không kiểm tra được catalog (có thể đang bận/cần đối soát); vẫn phục hồi bằng manifest: "+ex.Message);}
            }
            if(needsReconciliation) warnings.Add("Catalog cần đối soát; restore chỉ đọc manifest và bản đích, không checkpoint WAL hoặc sửa kho.");
            var omitted=manifest.OmittedSourceRelativePaths?.Select(ConflictPolicy.NormalizeRelativePath).Order(StringComparer.Ordinal).ToImmutableArray()??[];
            var known=!incomplete || manifest.OmittedSourceRelativePaths is not null;
            if(incomplete && !known)
            {
                if(catalog is not null && catalog.Jobs.Any(j=>j.JobId==manifest.JobId&&j.PlanDigest==manifest.PlanDigest&&j.SourceRootId==manifest.SourceRoot.RootId))
                {
                    var operations=catalog.Operations.Where(o=>o.JobId==manifest.JobId).ToArray();
                    omitted=operations.Select(o=>ConflictPolicy.NormalizeRelativePath(o.SourceRelativePath))
                        .Concat(catalog.Mappings.Where(m=>m.JobId==manifest.JobId).Select(m=>ConflictPolicy.NormalizeRelativePath(m.SourceRelativePath)))
                        .Except(manifest.Mappings.Select(m=>ConflictPolicy.NormalizeRelativePath(m.SourceRelativePath)),StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToImmutableArray();
                    known=operations.Length>0;
                }
                if(!known) warnings.Add("Manifest cũ không liệt kê đủ đường thiếu và catalog không cung cấp được; danh sách chưa xác định. Không coi là khôi phục toàn bộ.");
            }
            if(incomplete) warnings.Add("Khôi phục từ job chưa đầy đủ; các đường không có mapping không được khôi phục.");
            warnings.Add("Chỉ bảo toàn luồng dữ liệu chính, LastWriteUtc và thuộc tính hỗ trợ; không khôi phục ACL, ADS, EFS hay cấu trúc hard link.");
            var files=ImmutableArray.CreateBuilder<RestorePreviewFile>();
            foreach(var mapping in Select(manifest,request.SourceRelativePath))
            {
                ct.ThrowIfCancellationRequested(); string? error=null;
                try {if(verifyContent) await VerifyContentAsync(manifest,mapping,ct).ConfigureAwait(false);}
                catch(OperationCanceledException) {throw;}
                catch(Exception ex) {error=$"{ex.GetType().Name}: {ex.Message}";}
                files.Add(new(mapping.SourceRelativePath,mapping.ContentKey.Length,error is null,
                    Path.Exists(OutputPath(request.RestoreRoot,mapping.SourceRelativePath)),error));
            }
            return new RestorePreview(manifest,files.ToImmutable(),omitted,known,needsReconciliation,warnings.ToImmutable(),errors.ToImmutable());
        }
        catch(OperationCanceledException) {throw;}
        catch(Exception ex) {return new RestorePreview(null,[],[],false,false,warnings.ToImmutable(),[$"{ex.GetType().Name}: {ex.Message}"]);}
    },ct);

    public Task<RestoreResult> RestoreAsync(RestoreRequest request,IProgress<JobProgress>? progress,CancellationToken ct) => Task.Run(async ()=>
    {
        ownedStaging.Clear();
        var pending=new List<RestoreStagingFile>();
        var preview=await PreviewCoreAsync(request,false,ct).ConfigureAwait(false);
        var files=ImmutableArray.CreateBuilder<RestoreFileResult>();
        var warnings=preview.Warnings.ToBuilder();
        RestoreResult Result(string? error) => new(files.ToImmutable(),preview.FromIncompleteJob,
            error is null && files.All(f=>f.State==RestoreFileState.Restored),
            error is null && !preview.FromIncompleteJob && string.IsNullOrEmpty(request.SourceRelativePath) && files.All(f=>f.State==RestoreFileState.Restored),
            preview.OmittedSourcePaths,preview.OmittedPathsKnown,warnings.ToImmutable(),error)
            {PendingStaging=pending.Where(ownedStaging.ContainsKey).ToImmutableArray()};
        if(!preview.CanRestore) return Result(string.Join("; ",preview.Errors));
        var manifest=preview.Manifest!;
        try
        {
            using var destination=DirectoryReadLease.Acquire(manifest.DestinationRoot.DisplayPath,ct);
            RequireDestination(manifest,destination);
            using var anchor=await GuardRootAsync(request.RestoreRoot,manifest,ct).ConfigureAwait(false);
            var restore=WindowsPathGuard.Normalize(request.RestoreRoot);
            ct.ThrowIfCancellationRequested();
            if(!Directory.Exists(restore)) {NativeMethods.CreateNewDirectory(restore);io.Checkpoint("RestoreRootCreated",Guid.Empty);}
            using var restoreLease=DirectoryReadLease.Acquire(restore,ct);
            // Leaf mới có thể bị thay sau CreateNew. Kiểm dưới lease giữ đến hết restore,
            // trước staging đầu tiên, kể cả nguồn cũ được đổi tên vào đường này.
            if(restoreLease.ContainsIdentity(manifest.SourceRoot.Identity)||restoreLease.ContainsIdentity(manifest.DestinationRoot.Identity))
                throw new IOException("Restore root hiện trỏ root nguồn/kho; không ghi.");
            if(Directory.EnumerateFileSystemEntries(restore).Any())
                throw new IOException("Restore root đã có nội dung sau kiểm tra; không ghi.");
            foreach(var mapping in Select(manifest,request.SourceRelativePath))
            {
                try
                {
                    ct.ThrowIfCancellationRequested(); RequireDestination(manifest,destination);
                    await RestoreFileAsync(manifest,mapping,restore,pending,warnings,progress,files.Count,preview.Files.Length,ct).ConfigureAwait(false);
                    files.Add(new(mapping.SourceRelativePath,RestoreFileState.Restored,null));
                }
                catch(OperationCanceledException) {files.Add(new(mapping.SourceRelativePath,RestoreFileState.Cancelled,"Đã hủy; giữ staging hoặc file đã commit, không sửa kho."));}
                catch(Exception ex) {files.Add(new(mapping.SourceRelativePath,RestoreFileState.Failed,$"{ex.GetType().Name}: {ex.Message}"));}
            }
            return Result(files.Any(f=>f.State!=RestoreFileState.Restored) ? "Một số đường dẫn chưa khôi phục; xem kết quả từng file." : null);
        }
        catch(OperationCanceledException) {return Result("Đã hủy khôi phục; kho được giữ nguyên.");}
        catch(Exception ex) {return Result($"Khôi phục chưa hoàn tất: {ex.GetType().Name}: {ex.Message}");}
    },ct);

    private static IEnumerable<ManifestMapping> Select(BackupManifest manifest,string? filter)
    {
        if(string.IsNullOrEmpty(filter)) return manifest.Mappings;
        filter=ConflictPolicy.NormalizeRelativePath(filter.TrimEnd('\\','/'));
        var selected=manifest.Mappings.Where(m=>
        {
            var path=ConflictPolicy.NormalizeRelativePath(m.SourceRelativePath);
            return path.Equals(filter,StringComparison.OrdinalIgnoreCase)||path.StartsWith(filter+"\\",StringComparison.OrdinalIgnoreCase);
        }).ToArray();
        if(selected.Length==0) throw new ArgumentException("Không có mapping nào khớp file/cây con đã chọn.");
        return selected;
    }

    private static string OutputPath(string root,string relative) => Path.Combine(WindowsPathGuard.Normalize(root),ConflictPolicy.NormalizeRelativePath(relative));
    private static void RequireDestination(BackupManifest manifest,DirectoryReadLease lease)
    {
        if(NativeMethods.GetInfo(lease.RootHandle,manifest.DestinationRoot.DisplayPath).Identity!=manifest.DestinationRoot.Identity)
            throw new IOException("Root/volume kho khác manifest; không đọc nhầm ổ.");
    }
    private static async Task<DirectoryReadLease> GuardRootAsync(string root,BackupManifest manifest,CancellationToken ct,bool requireEmpty=true)
    {
        root=WindowsPathGuard.Normalize(root);
        foreach(var excluded in new[]{manifest.SourceRoot.DisplayPath,manifest.DestinationRoot.DisplayPath})
            if(WindowsPathGuard.IsWithin(root,excluded)||WindowsPathGuard.IsWithin(excluded,root)) throw new IOException("Restore root phải tách khỏi nguồn và đích kho, không được trùng/lồng nhau.");
        var exists=Directory.Exists(root);
        if(Path.Exists(root)&&!exists) throw new IOException("Restore root không phải thư mục.");
        var lease=DirectoryReadLease.Acquire(exists ? root : Path.GetDirectoryName(root)!,ct);
        try
        {
            if(lease.ContainsIdentity(manifest.SourceRoot.Identity)||lease.ContainsIdentity(manifest.DestinationRoot.Identity)) throw new IOException("Restore root là alias/lồng trong root nguồn hoặc kho.");
            if(exists)
            {
                foreach(var excluded in new[]{manifest.SourceRoot.DisplayPath,manifest.DestinationRoot.DisplayPath}.Where(Directory.Exists))
                {
                    var guard=await new WindowsPathGuard().ValidateAsync(root,excluded,ct).ConfigureAwait(false);
                    if(!guard.IsValid) throw new IOException(string.Join("; ",guard.Errors));
                }
                if(requireEmpty&&Directory.EnumerateFileSystemEntries(root).Any()) throw new IOException("Restore root phải trống; không ghi đè nội dung đã có.");
            }
            return lease;
        }
        catch {lease.Dispose(); throw;}
    }

    private static async Task VerifyContentAsync(BackupManifest manifest,ManifestMapping mapping,CancellationToken ct)
    {
        var path=BackupRunContext.DataPath(manifest.DestinationRoot.DisplayPath,mapping.DestinationRelativePath,true);
        using var parent=DirectoryReadLease.Acquire(Path.GetDirectoryName(path)!,ct);
        using var metadata=BackupStoreSession.OpenRegularMetadata(path,mutable:false);
        using var handle=NativeMethods.OpenData(path);
        await using var input=new FileStream(handle,FileAccess.Read,64*1024,isAsync:true);
        if(await new Sha256ContentHasher().ComputeAsync(input,ct).ConfigureAwait(false)!=mapping.ContentKey) throw new IOException("Bản đích thiếu/khác ContentKey; không thay bằng file cùng tên.");
    }

    private async Task RestoreFileAsync(BackupManifest manifest,ManifestMapping mapping,string restore,List<RestoreStagingFile> pending,ImmutableArray<string>.Builder warnings,IProgress<JobProgress>? progress,int completed,int total,CancellationToken ct)
    {
        var capacity=io.GetCapacity(restore);
        if(capacity.FileSystem.Equals("FAT32",StringComparison.OrdinalIgnoreCase)&&mapping.ContentKey.Length>uint.MaxValue)
            throw new IOException("FAT32: file vượt 4 GiB - 1 byte; không bắt đầu khôi phục.");
        if(capacity.AvailableBytes<mapping.ContentKey.Length) throw new IOException("InsufficientSpace: không đủ dung lượng phục hồi, chưa tạo staging.");
        var source=BackupRunContext.DataPath(manifest.DestinationRoot.DisplayPath,mapping.DestinationRelativePath,true);
        using var parents=DirectoryReadLease.Acquire(Path.GetDirectoryName(source)!,ct);
        using var metadata=BackupStoreSession.OpenRegularMetadata(source,mutable:false);
        using var handle=NativeMethods.OpenData(source);
        var sourceBefore=NativeMethods.GetInfo(handle,source);
        await using var input=io.OpenRead(handle,source);
        var operation=Guid.NewGuid(); var stage=Path.Combine(restore,operation+".restore.tmp");
        FileIdentity identity;
        RestoreStagingFile proof;
        io.Checkpoint("RestoreBeforeCopy",operation);
        await using(var output=io.CreateStaging(stage))
        {
            identity=NativeMethods.GetInfo(output.SafeFileHandle,stage).Identity;
            proof=new(stage,identity);pending.Add(proof);
            using(var root=DirectoryReadLease.Acquire(restore,ct))
                ownedStaging[proof]=new(restore,NativeMethods.GetInfo(root.RootHandle,restore).Identity,manifest.SourceRoot.Identity,manifest.DestinationRoot.Identity);
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer=ArrayPool<byte>.Shared.Rent(1024*1024); long copied=0; var last=Environment.TickCount64;
            try
            {
                int count;
                while((count=await input.ReadAsync(buffer.AsMemory(0,1024*1024),ct).ConfigureAwait(false))!=0)
                {
                    await output.WriteAsync(buffer.AsMemory(0,count),ct).ConfigureAwait(false); copied+=count;
                    hash.AppendData(buffer,0,count);
                    io.Checkpoint("RestoreDuringCopy",operation);
                    if(Environment.TickCount64-last>=100) {progress?.Report(new("Đang khôi phục",completed,total,copied,copied,mapping.SourceRelativePath)); last=Environment.TickCount64;}
                }
            }
            finally {ArrayPool<byte>.Shared.Return(buffer);}
            if(new ContentKey(copied,Convert.ToHexStringLower(hash.GetHashAndReset()))!=mapping.ContentKey)
                throw new IOException("Bản đích khác ContentKey; staging không được commit.");
            await output.FlushAsync(ct).ConfigureAwait(false); output.Flush(true);
            ApplyMetadata(mapping,output,warnings); output.Flush(true);
        }
        using var staged=NativeMethods.OpenCommitRead(stage);
        if(NativeMethods.GetInfo(staged,stage).Identity!=identity) throw new IOException("Staging đã bị thay identity; giữ để kiểm tra.");
        await using var stagedInput=new FileStream(staged,FileAccess.Read,64*1024,isAsync:true);
        input.Position=0;
        if(!await VerifiedByteComparison.CompareAsync(input,stagedInput,mapping.ContentKey,ct).ConfigureAwait(false)) throw new IOException("Bytes/ContentKey staging khác bản đích; không commit.");
        var sourceAfter=NativeMethods.GetInfo(handle,source);
        if(sourceBefore.Identity!=sourceAfter.Identity || sourceBefore.Length!=sourceAfter.Length || sourceBefore.LastWriteUtc!=sourceAfter.LastWriteUtc)
            throw new IOException("Bản đích thay đổi trong phiên xác minh.");
        if(NativeMethods.GetInfo(staged,stage).Identity!=identity) throw new IOException("Staging thay đổi identity sau xác minh.");
        var final=OutputPath(restore,mapping.SourceRelativePath);
        var leases=new List<DirectoryReadLease>();
        try
        {
            var current=restore;
            foreach(var part in Path.GetRelativePath(restore,Path.GetDirectoryName(final)!).Split(Path.DirectorySeparatorChar))
            {
                if(part==".") continue; ct.ThrowIfCancellationRequested(); current=Path.Combine(current,part);
                if(!Path.Exists(current)) NativeMethods.CreateNewDirectory(current);
                var parent=DirectoryReadLease.Acquire(current,ct); leases.Add(parent);
                if(parent.ContainsIdentity(manifest.SourceRoot.Identity)||parent.ContainsIdentity(manifest.DestinationRoot.Identity))
                    throw new IOException("Thư mục nhận đã chứa identity nguồn/kho; không ghi vào nguồn đã đổi tên.");
            }
            ct.ThrowIfCancellationRequested(); io.Checkpoint("RestoreBeforeRename",operation);
            ct.ThrowIfCancellationRequested(); io.MoveNoReplace(stage,final);
            ownedStaging.TryRemove(proof,out _);
            using var finalMetadata=BackupStoreSession.OpenRegularMetadata(final,mutable:false);
            using var finalHandle=NativeMethods.OpenData(final);
            if(NativeMethods.GetInfo(finalHandle,final).Identity!=identity) throw new IOException("Final restore khác staging identity.");
            // stagedInput vẫn giữ chính file đã đối chiếu/hash, không chia sẻ ghi;
            // final có cùng identity nên không cần đọc lại toàn bộ nội dung sau đổi tên.
            if(NativeMethods.GetInfo(finalHandle,final).Length!=mapping.ContentKey.Length || NativeMethods.GetInfo(staged,final).Identity!=identity)
                throw new IOException("Final restore khác file staging đã xác minh.");
            progress?.Report(new("Đã khôi phục file",completed+1,total,mapping.ContentKey.Length,mapping.ContentKey.Length,mapping.SourceRelativePath));
        }
        finally {for(var i=leases.Count-1;i>=0;i--) leases[i].Dispose();}
    }

    private static void ApplyMetadata(ManifestMapping mapping,FileStream staging,ImmutableArray<string>.Builder warnings)
    {
        try
        {
            using var json=JsonDocument.Parse(mapping.OriginalMetadata);
            var time=json.RootElement.GetProperty("LastWriteUtc").GetDateTimeOffset();
            if(time.Offset!=TimeSpan.Zero) throw new InvalidDataException("LastWriteUtc không UTC.");
            File.SetLastWriteTimeUtc(staging.SafeFileHandle,time.UtcDateTime);
            var attributes=(FileAttributes)json.RootElement.GetProperty("Attributes").GetInt32();
            const FileAttributes supported=FileAttributes.Archive|FileAttributes.Hidden|FileAttributes.ReadOnly|FileAttributes.NotContentIndexed;
            var applied=attributes&supported;
            File.SetAttributes(staging.SafeFileHandle,applied==0 ? FileAttributes.Normal : applied);
            if((attributes&~(supported|FileAttributes.Normal))!=0) warnings.Add(mapping.SourceRelativePath+": có thuộc tính ngoài phạm vi, không khôi phục tất cả metadata.");
        }
        catch(Exception ex) when(ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IOException or UnauthorizedAccessException or ArgumentException)
        {warnings.Add(mapping.SourceRelativePath+": metadata không khôi phục đầy đủ: "+ex.Message);}
    }
}
