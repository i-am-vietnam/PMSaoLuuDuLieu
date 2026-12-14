using System.Collections.Immutable;
using System.Diagnostics;
using SmartBackupMove.Core.Abstractions;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Windows;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Recovery;

namespace SmartBackupMove.Infrastructure.Planning;

public sealed record PlanningResult(BackupPlan Plan, ScanResult SourceScan, ScanResult DestinationScan);

public sealed class PlanningService(IContentHasher? hasher = null, IByteComparer? comparer = null)
{
    private readonly IContentHasher contentHasher = hasher ?? new Sha256ContentHasher();
    private readonly IByteComparer byteComparer = comparer ?? new StreamingByteComparer();

    public Task<PlanningResult> BuildAsync(BackupRequest request, CancellationToken cancellationToken, IProgress<JobProgress>? progress = null) =>
        Task.Run(() => BuildCoreAsync(request, cancellationToken, progress), cancellationToken);

    private async Task<PlanningResult> BuildCoreAsync(BackupRequest request, CancellationToken cancellationToken, IProgress<JobProgress>? progress)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var earlySource = InspectRoot(request.SourceRoot);
        var earlyDestination = InspectRoot(request.DestinationRoot);
        if (earlySource is not null || earlyDestination is not null)
        {
            var notScanned = new ScanResult([], ["Chưa quét vì root còn lại không hợp lệ hoặc là placeholder cloud."], [], false, new("", ""));
            return CreatePlan(request, earlySource ?? notScanned, earlyDestination ?? notScanned, new([], 0, 0));
        }
        var guard = await new WindowsPathGuard().ValidateAsync(request.SourceRoot, request.DestinationRoot, cancellationToken).ConfigureAwait(false);
        if (!guard.IsValid)
        {
            var failed = new ScanResult([], guard.Errors, [], false, new("", ""));
            return CreatePlan(request, failed, failed, new([], 0, 0));
        }
        var source = await new FileScanner(contentHasher).ScanAsync(request.SourceRoot, cancellationToken, progress).ConfigureAwait(false);
        var lengths = source.Files.Where(f => PathFilter.Includes(f.RelativePath, request.Filters)).Select(f => f.Length).ToHashSet();
        var destination = await new FileScanner(contentHasher, lengths.Contains).ScanAsync(request.DestinationRoot, cancellationToken, progress).ConfigureAwait(false);
        return await BuildFromScansAsync(request, source, destination, cancellationToken, progress).ConfigureAwait(false);
    }

    public Task<PlanningResult> BuildFromScansAsync(BackupRequest request, ScanResult source, ScanResult destination,
        CancellationToken cancellationToken, IProgress<JobProgress>? progress = null) => Task.Run(async () =>
    {
        var checks = ImmutableArray.CreateBuilder<ByteComparison>();
        long bytesRead = 0;
        var duplicatePaths = new HashSet<string>(StringComparer.Ordinal);
        var byKey = destination.Files.Where(f => f.ContentKey is not null && !ContentLocationPolicy.IsStaging(f.RelativePath))
            .GroupBy(f => f.ContentKey!).ToDictionary(g => g.Key, g => g.OrderBy(f => f.RelativePath, StringComparer.Ordinal).ToArray());
        var groups = new Dictionary<ContentKey, List<(FileSnapshot Representative, FileSnapshot? Destination)>>();
        var watch = Stopwatch.StartNew();
        long lastProgress = -100;
        long completed = 0;
        var currentSource = InspectRoot(request.SourceRoot);
        var currentDestination = InspectRoot(request.DestinationRoot);
        if (currentSource is not null || currentDestination is not null)
            return CreatePlan(request, currentSource ?? source, currentDestination ?? destination, new([], 0, 0));
        var guard = await new WindowsPathGuard().ValidateAsync(request.SourceRoot, request.DestinationRoot, cancellationToken).ConfigureAwait(false);
        if (!guard.IsValid || guard.SourceIdentity != source.RootIdentity || guard.DestinationIdentity != destination.RootIdentity)
            source = source with { IsComplete = false, Errors = source.Errors.AddRange(guard.Errors).Add("Định danh root phải khớp lượt quét; cần quét lại.") };
        var baselines=ImmutableArray.CreateBuilder<BaselineEvidence>();
        if(source.IsComplete && destination.IsComplete)
        {
            try
            {
                var recovery=await new RecoveryService(request.DestinationRoot).InspectAsync(cancellationToken).ConfigureAwait(false);
                if(recovery.RequiresReconciliation || !recovery.VolumeMatches || recovery.Error is not null || recovery.Items.Any(i=>i.BlocksNewJobs&&i.Kind!=RecoveryKind.MissingLocation))
                    throw new IOException("Kho còn công việc cần đối soát; chọn Kiểm tra/đối soát kho. "+recovery.Error);
                var snapshot=await SqliteBackupCatalog.ReadForPreviewAsync(request.DestinationRoot,cancellationToken).ConfigureAwait(false);
                var root=snapshot?.Roots.SingleOrDefault(r=>r.Identity==source.RootIdentity);
                if(snapshot is not null && root is not null)
                    foreach(var file in source.Files.Where(f=>PathFilter.Includes(f.RelativePath,request.Filters)))
                        if(BaselineHistory.Latest(snapshot,root.RootId,file.RelativePath) is { } mapping)
                        {
                            var location=snapshot.Locations.Single(l=>l.LocationId==mapping.LocationId);
                            await using var verified=await BaselineFileSession.OpenAsync(request.DestinationRoot,location,cancellationToken).ConfigureAwait(false);
                            baselines.Add(new(mapping,location,verified.State));
                        }
                if(recovery.Items.Any(i=>i.Kind==RecoveryKind.MissingLocation && !baselines.Any(b=>b.Location.LocationId==i.LocationId)))
                    throw new IOException("Kho còn location thiếu/đổi chưa đối soát, ngoài các baseline đang xem trước.");
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or InvalidOperationException or NotSupportedException)
            {destination=destination with {IsComplete=false,Errors=destination.Errors.Add("Không đọc được baseline an toàn: "+ex.Message)};}
        }
        if (source.IsComplete && destination.IsComplete && source.CloudExclusions.IsEmpty && destination.CloudExclusions.IsEmpty)
        {
            foreach (var file in source.Files.Where(f => PathFilter.Includes(f.RelativePath, request.Filters)).OrderBy(f => f.RelativePath, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (file.ContentKey is not { } key)
                    continue;
                if (!groups.TryGetValue(key, out var contentGroups))
                    groups[key] = contentGroups = [];
                var alreadyCompared = new HashSet<string>(StringComparer.Ordinal);
                var found = false;
                foreach (var group in contentGroups)
                {
                    var target = group.Destination ?? group.Representative;
                    var targetIsSource = group.Destination is null;
                    var result = await CompareAsync(file, target, targetIsSource).ConfigureAwait(false);
                    if (!targetIsSource)
                        alreadyCompared.Add(target.RelativePath);
                    if (result.State == VerificationState.BytesEqual) { found = true; break; }
                }
                if (!found)
                {
                    FileSnapshot? chosen=null;
                    if (byKey.TryGetValue(key, out var candidates))
                    {
                        foreach (var candidate in candidates.Where(c => !alreadyCompared.Contains(c.RelativePath)))
                            if ((await CompareAsync(file, candidate, false).ConfigureAwait(false)).State == VerificationState.BytesEqual)
                            {chosen=candidate;break;}
                        if(chosen is not null)
                            foreach(var candidate in candidates.Where(c=>c.RelativePath!=chosen.RelativePath)) duplicatePaths.Add(candidate.RelativePath);
                    }
                    contentGroups.Add((file, chosen));
                }
                completed++;
                Report(file.RelativePath);
            }
        }
        Report(null, force: true);
        duplicatePaths.ExceptWith(checks.Where(c=>!c.TargetIsSource).Select(c=>c.Target.RelativePath));
        return CreatePlan(request, source, destination, new(checks.ToImmutable(), bytesRead, 0){Baselines=baselines.ToImmutable(),PossibleDuplicatePaths=duplicatePaths.Order(StringComparer.Ordinal).ToImmutableArray()});

        async Task<ByteComparison> CompareAsync(FileSnapshot file, FileSnapshot target, bool targetIsSource)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ByteComparison result;
            var sourceValidated = false;
            try
            {
                var sourcePath = CheckedPath(request.SourceRoot, file.RelativePath);
                var targetRoot = targetIsSource ? request.SourceRoot : request.DestinationRoot;
                var targetPath = CheckedPath(targetRoot, target.RelativePath);
                using var sourceLease = DirectoryReadLease.Acquire(Path.GetDirectoryName(sourcePath)!, cancellationToken);
                using var targetLease = DirectoryReadLease.Acquire(Path.GetDirectoryName(targetPath)!, cancellationToken);
                using var sourceRootHandle = NativeMethods.OpenMetadata(request.SourceRoot, stable: true);
                using var targetRootHandle = NativeMethods.OpenMetadata(targetRoot, stable: true);
                if (NativeMethods.GetInfo(sourceRootHandle, request.SourceRoot).Identity != source.RootIdentity ||
                    NativeMethods.GetInfo(targetRootHandle, targetRoot).Identity != (targetIsSource ? source.RootIdentity : destination.RootIdentity))
                    throw new IOException("Định danh root thay đổi trong phiên đối chiếu; cần quét lại.");
                CloudPlaceholderException.Check(sourcePath, File.GetAttributes(sourcePath));
                CloudPlaceholderException.Check(targetPath, File.GetAttributes(targetPath));
                using var sourceMetadata = NativeMethods.OpenMetadata(sourcePath, stable: true);
                ValidateSnapshot(NativeMethods.GetInfo(sourceMetadata, sourcePath), file, sourcePath);
                sourceValidated = true;
                using var targetMetadata = NativeMethods.OpenMetadata(targetPath, stable: true);
                ValidateSnapshot(NativeMethods.GetInfo(targetMetadata, targetPath), target, targetPath);
                using var sourceHandle = NativeMethods.OpenData(sourcePath);
                using var targetHandle = NativeMethods.OpenData(targetPath);
                ValidateSnapshot(NativeMethods.GetInfo(sourceHandle, sourcePath), file, sourcePath);
                ValidateSnapshot(NativeMethods.GetInfo(targetHandle, targetPath), target, targetPath);
                await using var a = new FileStream(sourceHandle, FileAccess.Read, 64 * 1024, isAsync: true);
                await using var b = new FileStream(targetHandle, FileAccess.Read, 64 * 1024, isAsync: true);
                await using var countedA = new ProgressReadStream(a, count => { bytesRead += count; Report(file.RelativePath); });
                await using var countedB = new ProgressReadStream(b, count => { bytesRead += count; Report(file.RelativePath); });
                var equal = await byteComparer.AreEqualAsync(countedA, countedB, cancellationToken).ConfigureAwait(false);
                ValidateSnapshot(NativeMethods.GetInfo(sourceHandle, sourcePath), file, sourcePath);
                ValidateSnapshot(NativeMethods.GetInfo(targetHandle, targetPath), target, targetPath);
                result = new(file, target, targetIsSource, equal ? VerificationState.BytesEqual : VerificationState.Mismatch);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                result = new(file, target, targetIsSource, VerificationState.Missing, ex.Message);
                if (ex is CloudPlaceholderException cloud)
                {
                    if (WindowsPathGuard.IsWithin(cloud.EntryPath, WindowsPathGuard.Normalize(request.DestinationRoot)))
                        destination = AddCloud(destination, request.DestinationRoot, cloud);
                    else
                        source = AddCloud(source, request.SourceRoot, cloud);
                }
                if (!sourceValidated || targetIsSource)
                    source = source with { IsComplete = false, Errors = source.Errors.Add($"{file.RelativePath}: {ex.Message}") };
            }
            checks.Add(result);
            return result;
        }

        void Report(string? path, bool force = false)
        {
            if (progress is null || (!force && watch.ElapsedMilliseconds - lastProgress < 100))
                return;
            lastProgress = watch.ElapsedMilliseconds;
            progress.Report(new("Đối chiếu bytes", completed, source.Files.Length, bytesRead, 0, path));
        }
    }, cancellationToken);

    private static PlanningResult CreatePlan(BackupRequest request, ScanResult source, ScanResult destination, PlanningEvidence evidence) =>
        new(new BackupPlanner(DateTimeOffset.UtcNow, Guid.NewGuid()).Build(request, source, destination, evidence), source, destination);

    private static ScanResult? InspectRoot(string root)
    {
        try
        {
            var attributes = File.GetAttributes(WindowsPathGuard.Normalize(root));
            if (EntryClassifier.Classify(attributes) != EntryKind.CloudPlaceholder)
                return null;
            const string reason = "Root placeholder cloud/offline: chưa được sao lưu; không mở hoặc hydrate.";
            return new ScanResult([], [], [root + ": " + reason], false, new("", ""))
            { CloudExclusions = [new(".", (attributes & FileAttributes.Directory) != 0, attributes, reason)] };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return new([], [root + ": " + ex.Message], [], false, new("", ""));
        }
    }

    internal static string CheckedPath(string root, string relative)
    {
        if (Path.IsPathRooted(relative) || relative.Replace('/', '\\').Split('\\').Any(p => p is ".." or "." || p.Contains(':')))
            throw new ArgumentException("Đường dẫn tương đối không hợp lệ.", nameof(relative));
        var full = Path.GetFullPath(Path.Combine(root, relative));
        if (!WindowsPathGuard.IsWithin(full, WindowsPathGuard.Normalize(root)))
            throw new ArgumentException("Đường dẫn thoát root.", nameof(relative));
        return full;
    }

    private static void ValidateSnapshot(NativeMethods.HandleInfo info, FileSnapshot snapshot, string path)
    {
        CloudPlaceholderException.Check(path, (FileAttributes)info.Attributes);
        if (EntryClassifier.Classify((FileAttributes)info.Attributes) != EntryKind.File ||
            info.Identity.VolumeId != snapshot.VolumeId || info.Identity.FileId != snapshot.FileId ||
            info.Length != snapshot.Length || info.LastWriteUtc != snapshot.LastWriteUtc)
            throw new IOException($"{path}: file đã đổi/không đọc được an toàn; cần quét lại.");
    }

    private static ScanResult AddCloud(ScanResult scan, string root, CloudPlaceholderException cloud) => scan with
    {
        IsComplete = false,
        Exclusions = scan.Exclusions.Add(cloud.Message),
        CloudExclusions = scan.CloudExclusions.Add(new(Path.GetRelativePath(root, cloud.EntryPath),
            (cloud.Attributes & FileAttributes.Directory) != 0, cloud.Attributes, cloud.Message))
    };
}
