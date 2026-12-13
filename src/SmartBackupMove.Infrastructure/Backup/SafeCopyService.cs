using System.Buffers;
using System.Security.Cryptography;
using System.Text.Json;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Storage;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.Backup;

internal sealed class SafeCopyService(BackupRunContext context)
{
    internal async Task<CommittedBackupFile> ProcessAsync(PlannedFileAction action,JournalOperation operation,ContentLocation? dependency,CancellationToken ct)
    {
        var state=OperationState.Planned;
        var target=action.TargetRelativePath;
        var renamed=false;
        var mappingCommitted=false;
        var openingSource=false;
        try
        {
            // §8.1: chỉ sau kiểm root/volume/chain mới mở nguồn hoặc ghi đích.
            context.CheckRoots(ct);
            var baseline=context.Plan.Baselines.SingleOrDefault(b=>b.Mapping.MappingId==action.PreviousMappingId);
            await using var baselineSession=baseline is null ? null : await BaselineFileSession.OpenAsync(context.Destination.DisplayPath,baseline.Location,ct).ConfigureAwait(false);
            if(baselineSession?.State==VerificationState.Mismatch)
            {
                await context.Catalog.MarkLocationInvalidAsync(baseline!.Location.LocationId,ct).ConfigureAwait(false);
                throw new BackupFileException("Đích đã bị sửa bên ngoài — cần quyết định; giữ nguồn và mọi bản đích.",OperationState.Conflict);
            }
            if(baselineSession is not null && baselineSession.State!=VerificationState.BytesEqual)
                throw new BackupFileException("NeedsRescan: không xác minh được bản baseline: "+baselineSession.Error,OperationState.NeedsRescan);
            if(action.Source.ContentKey is not { } expected) throw new BackupFileException("NeedsRescan: nguồn thiếu hash đầy đủ.",OperationState.NeedsRescan);
            var isCopy=action.Kind is ActionKind.CopyNew or ActionKind.KeepBothVersion;
            if(isCopy)
            {
                var capacity=context.IO.GetCapacity(context.Destination.DisplayPath);
                if(capacity.FileSystem.Equals("FAT32",StringComparison.OrdinalIgnoreCase) && action.Source.Length>uint.MaxValue)
                    throw new IOException("FAT32: kích thước vượt 4 GiB - 1 byte; không bắt đầu chép.");
                if(capacity.AvailableBytes<action.Source.Length) throw new IOException("InsufficientSpace: không đủ dung lượng trống.");
            }
            var sourcePath=BackupRunContext.DataPath(context.Source.DisplayPath,action.Source.RelativePath,false);
            openingSource=true;
            using var sourceParents=DirectoryReadLease.Acquire(Path.GetDirectoryName(sourcePath)!,ct);
            CloudPlaceholderException.Check(sourcePath,File.GetAttributes(sourcePath));
            using var sourceMetadata=NativeMethods.OpenMetadata(sourcePath,stable:true);
            ValidateSource(NativeMethods.GetInfo(sourceMetadata,sourcePath),action.Source);
            // §8.2–3: OpenData share Read, giữ identity/content ổn định đến hết mapping transaction.
            using var sourceHandle=NativeMethods.OpenData(sourcePath);
            ValidateSource(NativeMethods.GetInfo(sourceHandle,sourcePath),action.Source);
            await using var source=context.IO.OpenRead(sourceHandle,sourcePath);
            openingSource=false;
            ContentLocation location;
            if(isCopy)
            {
                // §8.4: commit intent TRƯỚC mọi staging CreateNew.
                await context.Journal.TransitionAsync(operation.OperationId,state,OperationState.CopyIntent,ct).ConfigureAwait(false);
                state=OperationState.CopyIntent;
                context.IO.Checkpoint("AfterCopyIntent",operation.OperationId);
                var staging=Path.Combine(context.Session.StorePath,"staging",operation.OperationId+".tmp");
                FileIdentity stagingIdentity;
                ContentKey readKey;
                // §8.5–7: CreateNew, buffer/hash nguồn, flush disk và đóng writer.
                await using(var output=context.IO.CreateStaging(staging))
                {
                    var created=NativeMethods.GetInfo(output.SafeFileHandle,staging);
                    if(created.Identity.VolumeId!=context.Plan.DestinationRootIdentity.VolumeId ||
                        EntryClassifier.Classify((FileAttributes)created.Attributes)!=EntryKind.File || created.NumberOfLinks!=1)
                        throw new IOException("Staging không phải file mới an toàn trên volume đích.");
                    stagingIdentity=created.Identity;
                    await context.Journal.SetStagingIdentityAsync(operation.OperationId,stagingIdentity,ct).ConfigureAwait(false);
                    await context.Journal.TransitionAsync(operation.OperationId,state,OperationState.Copying,ct).ConfigureAwait(false);
                    state=OperationState.Copying;
                    readKey=await CopyAndHashAsync(source,output,action.Source.RelativePath,operation.OperationId,ct).ConfigureAwait(false);
                    await output.FlushAsync(ct).ConfigureAwait(false);
                    output.Flush(flushToDisk:true);
                }
                ValidateSource(NativeMethods.GetInfo(sourceHandle,sourcePath),action.Source);
                if(readKey!=expected) throw new BackupFileException("NeedsRescan: hash bytes đọc nguồn khác kế hoạch.",OperationState.NeedsRescan);
                // §8.7–8: mở lại và hash toàn staging; handle share Delete cho rename, không share Write.
                CloudPlaceholderException.Check(staging,File.GetAttributes(staging));
                using var staged=NativeMethods.OpenCommitRead(staging);
                RequireFinal(NativeMethods.GetInfo(staged,staging),stagingIdentity,expected);
                await using(var stagedReader=context.IO.OpenRead(staged,staging))
                {
                    var stageKey=await new Sha256ContentHasher().ComputeAsync(stagedReader,ct).ConfigureAwait(false);
                    if(stageKey!=readKey) throw new IOException("StagingHashMismatch: staging khác bytes nguồn; không commit.");
                    RequireFinal(NativeMethods.GetInfo(staged,staging),stagingIdentity,expected);
                    await context.Journal.TransitionAsync(operation.OperationId,state,OperationState.StagingVerified,ct).ConfigureAwait(false);
                    state=OperationState.StagingVerified;
                    context.IO.Checkpoint("AfterStagingVerified",operation.OperationId);
                    // §8.9: parent lease + identity/volume + intent final path trước mỗi lần rename.
                    var leases=new List<DirectoryReadLease>();
                    try
                    {
                        for(var attempt=0;attempt<10;attempt++)
                        {
                            target ??= action.Source.RelativePath;
                            var final=BackupRunContext.DataPath(context.Destination.DisplayPath,target,true);
                            context.CheckRoots(ct);
                            EnsureParents(final,leases,ct);
                            context.CheckRoots(ct);
                            RequireFinal(NativeMethods.GetInfo(staged,staging),stagingIdentity,expected);
                            await context.Journal.SetFinalPathAsync(operation.OperationId,target,ct).ConfigureAwait(false);
                            try {context.IO.MoveNoReplace(staging,final); renamed=true;}
                            catch(IOException ex)
                            {
                                if(!File.Exists(staging))
                                {
                                    renamed=true;
                                    throw new BackupFileException("RenameNeedsRecovery: staging đã rời vị trí nhưng thao tác báo lỗi. "+ex.Message,OperationState.NeedsRecovery);
                                }
                                if(!Path.Exists(final)) throw;
                                target=ConflictPolicy.CreateVersionPath(action.Source.RelativePath,expected,context.Job.CreatedUtc,operation.OperationId,attempt+1);
                                continue;
                            }
                            context.IO.Checkpoint("AfterRename",operation.OperationId);
                            // §8.10: final đúng identity staging VÀ toàn hash, rồi journal FileCommitted.
                            using var finalMetadata=BackupStoreSession.OpenRegularMetadata(final,mutable:false);
                            using var finalHandle=NativeMethods.OpenData(final);
                            var info=NativeMethods.GetInfo(finalHandle,final);
                            RequireFinal(info,stagingIdentity,expected);
                            await using var finalReader=context.IO.OpenRead(finalHandle,final);
                            if(await new Sha256ContentHasher().ComputeAsync(finalReader,ct).ConfigureAwait(false)!=readKey)
                                throw new IOException("FinalHashMismatch: giữ file cuối để đối soát, chưa có mapping.");
                            RequireFinal(NativeMethods.GetInfo(finalHandle,final),stagingIdentity,expected);
                            context.CheckRoots(ct);
                            await context.Journal.TransitionAsync(operation.OperationId,state,OperationState.FileCommitted,ct).ConfigureAwait(false);
                            state=OperationState.FileCommitted;
                            location=new(Guid.NewGuid(),context.Destination.RootId,readKey,target,info.Identity,DateTimeOffset.UtcNow,LocationState.Committed);
                            return await CommitMappingAsync(location).ConfigureAwait(false);
                        }
                        throw new IOException("Tên cuối tiếp tục bị chiếm sau 10 lần thử; giữ staging, không ghi đè.");
                    }
                    finally {for(var i=leases.Count-1;i>=0;i--) leases[i].Dispose();}
                }
            }
            else
            {
                // §6.3: dependency phải có MappingCommitted; luôn so bytes lại lúc dùng.
                target=dependency?.DestinationRelativePath ?? target;
                if(target is null) throw new BackupFileException("NeedsRescan: thiếu ứng viên đích.",OperationState.NeedsRescan);
                var path=BackupRunContext.DataPath(context.Destination.DisplayPath,target,true);
                using var parent=DirectoryReadLease.Acquire(Path.GetDirectoryName(path)!,ct);
                using var metadata=BackupStoreSession.OpenRegularMetadata(path,mutable:false);
                using var candidateHandle=NativeMethods.OpenData(path);
                var info=NativeMethods.GetInfo(candidateHandle,path);
                if(info.Identity.VolumeId!=context.Plan.DestinationRootIdentity.VolumeId || info.Length!=expected.Length)
                    throw new BackupFileException("NeedsRescan: ứng viên thay đổi hoặc khác volume.",OperationState.NeedsRescan);
                await using var candidate=context.IO.OpenRead(candidateHandle,path);
                if(!await new StreamingByteComparer().AreEqualAsync(source,candidate,ct).ConfigureAwait(false))
                    throw new BackupFileException("NeedsRescan: ứng viên bytes khác nguồn; không tái sử dụng.",OperationState.NeedsRescan);
                source.Position=0; candidate.Position=0;
                if(await new Sha256ContentHasher().ComputeAsync(source,ct).ConfigureAwait(false)!=expected ||
                    await new Sha256ContentHasher().ComputeAsync(candidate,ct).ConfigureAwait(false)!=expected)
                    throw new BackupFileException("NeedsRescan: ContentKey không khớp đối chiếu thực tế.",OperationState.NeedsRescan);
                ValidateSource(NativeMethods.GetInfo(sourceHandle,sourcePath),action.Source);
                RequireFinal(NativeMethods.GetInfo(candidateHandle,path),info.Identity,expected);
                var existing=context.Locations.FirstOrDefault(l=>l.DestinationRootId==context.Destination.RootId &&
                    l.DestinationRelativePath.Equals(target,StringComparison.OrdinalIgnoreCase));
                if(existing is not null && (existing.State!=LocationState.Committed || existing.Identity!=info.Identity || existing.ContentKey!=expected))
                    throw new BackupFileException("NeedsRescan: location catalog khác file thực; cần đối soát.",OperationState.NeedsRescan);
                location=existing ?? new(Guid.NewGuid(),context.Destination.RootId,expected,target,info.Identity,DateTimeOffset.UtcNow,LocationState.Committed);
                context.CheckRoots(ct);
                await context.Journal.SetFinalPathAsync(operation.OperationId,target,ct).ConfigureAwait(false);
                await context.Journal.TransitionAsync(operation.OperationId,state,OperationState.ExistingVerified,ct).ConfigureAwait(false);
                state=OperationState.ExistingVerified;
                return await CommitMappingAsync(location).ConfigureAwait(false);
            }

            async Task<CommittedBackupFile> CommitMappingAsync(ContentLocation committed)
            {
                ValidateSource(NativeMethods.GetInfo(sourceHandle,sourcePath),action.Source);
                context.CheckRoots(ct);
                var metadata=JsonSerializer.Serialize(new {action.Source.Length,action.Source.LastWriteUtc,action.Source.Attributes});
                var mapping=new SourceMapping(Guid.NewGuid(),context.Job.JobId,context.Source.RootId,action.Source.RelativePath,
                    action.Source.FileId,expected,committed.LocationId,metadata,action.PreviousMappingId);
                // §8.11: thành công chỉ sau location + mapping + journal transaction.
                await context.Catalog.CommitMappingAsync(committed,mapping,operation.OperationId,ct).ConfigureAwait(false);
                mappingCommitted=true;
                state=OperationState.MappingCommitted;
                context.IO.Checkpoint("AfterMapping",operation.OperationId);
                if(!context.Locations.Any(l=>l.LocationId==committed.LocationId)) context.Locations.Add(committed);
                return new(new(action.ActionId,operation.OperationId,action.Source.RelativePath,committed.DestinationRelativePath,state,isCopy,mapping.MappingId,null),committed);
            }
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or OperationCanceledException or Microsoft.Data.Sqlite.SqliteException)
        {
            if(mappingCommitted) throw;
            var failure=renamed ? OperationState.NeedsRecovery : ex is OperationCanceledException ? OperationState.Cancelled :
                ex is BackupFileException fileError ? fileError.State : OperationState.Failed;
            var message=(openingSource && ex is IOException && ex is not BackupFileException ? "BusyOrChanged: " : "") + ex.Message;
            try {await context.Journal.TransitionAsync(operation.OperationId,state,failure,CancellationToken.None).ConfigureAwait(false);}
            catch(Exception journalError) when(journalError is IOException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException)
            {message+=" | JournalFailure: "+journalError.Message; failure=OperationState.NeedsRecovery;}
            return new(new(action.ActionId,operation.OperationId,action.Source.RelativePath,target,failure,false,null,message),null);
        }
    }

    private async Task<ContentKey> CopyAndHashAsync(Stream source,Stream output,string relative,Guid operationId,CancellationToken ct)
    {
        var buffer=ArrayPool<byte>.Shared.Rent(1024*1024);
        try
        {
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long length=0;
            while(true)
            {
                ct.ThrowIfCancellationRequested();
                var read=await source.ReadAsync(buffer.AsMemory(0,1024*1024),ct).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested(); if(read==0) break;
                hash.AppendData(buffer,0,read); length=checked(length+read);
                await output.WriteAsync(buffer.AsMemory(0,read),ct).ConfigureAwait(false);
                context.IO.Checkpoint("DuringCopy",operationId);
                context.Report("Đang chép staging",relative,read,read);
            }
            return new(length,Convert.ToHexStringLower(hash.GetHashAndReset()));
        }
        finally {ArrayPool<byte>.Shared.Return(buffer);}
    }
    private void EnsureParents(string final,List<DirectoryReadLease> leases,CancellationToken ct)
    {
        var relative=Path.GetRelativePath(context.Destination.DisplayPath,Path.GetDirectoryName(final)!);
        var current=context.Destination.DisplayPath;
        if(relative==".") return;
        foreach(var part in relative.Split(Path.DirectorySeparatorChar))
        {
            ct.ThrowIfCancellationRequested(); current=Path.Combine(current,part);
            if(!Path.Exists(current))
            {
                try {NativeMethods.CreateNewDirectory(current);}
                catch(IOException) when(Directory.Exists(current)) { /* Acquire xác minh entry thắng cuộc ngay dưới đây. */ }
            }
            leases.Add(DirectoryReadLease.Acquire(current,ct));
        }
    }
    private static void ValidateSource(NativeMethods.HandleInfo info,FileSnapshot snapshot)
    {
        if(EntryClassifier.Classify((FileAttributes)info.Attributes)!=EntryKind.File || info.Identity!=new FileIdentity(snapshot.VolumeId,snapshot.FileId) ||
            info.Length!=snapshot.Length || info.LastWriteUtc!=snapshot.LastWriteUtc)
            throw new BackupFileException("NeedsRescan: nguồn/metadata/identity đã đổi so với kế hoạch.",OperationState.NeedsRescan);
    }
    private static void RequireFinal(NativeMethods.HandleInfo info,FileIdentity identity,ContentKey key)
    {
        if(EntryClassifier.Classify((FileAttributes)info.Attributes)!=EntryKind.File || info.Identity!=identity || info.Length!=key.Length || info.NumberOfLinks!=1)
            throw new IOException("Staging/final identity, kích thước hoặc loại file không khớp chứng cứ.");
    }
}
