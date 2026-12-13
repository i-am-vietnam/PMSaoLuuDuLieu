using System.Collections.Immutable;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SmartBackupMove.Core.Abstractions;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.Infrastructure.FileSystem;

public sealed class FileScanner(IContentHasher? hasher = null, Func<long, bool>? shouldHashLength = null) : IFileScanner
{
    private readonly IContentHasher contentHasher = hasher ?? new Sha256ContentHasher();

    public Task<ScanResult> ScanAsync(string root, CancellationToken cancellationToken, IProgress<JobProgress>? progress = null) =>
        Task.Run(() => ScanCoreAsync(root, cancellationToken, progress), cancellationToken);

    private async Task<ScanResult> ScanCoreAsync(string root, CancellationToken ct, IProgress<JobProgress>? progress)
    {
        var files = ImmutableArray.CreateBuilder<FileSnapshot>();
        var errors = ImmutableArray.CreateBuilder<string>();
        var exclusions = ImmutableArray.CreateBuilder<string>();
        var warnings = ImmutableArray.CreateBuilder<string>();
        var cloudExclusions = ImmutableArray.CreateBuilder<CloudPlaceholderExclusion>();
        var directories = ImmutableArray.CreateBuilder<string>();
        var rootIdentity = new FileIdentity("", "");
        var rootId = Guid.Empty;
        long bytesRead = 0;
        var watch = Stopwatch.StartNew();
        var lastProgress = TimeSpan.MinValue;
        var contentsComplete = true;
        try
        {
            root = WindowsPathGuard.Normalize(root);
            var initialAttributes = File.GetAttributes(root);
            if (EntryClassifier.Classify(initialAttributes) == EntryKind.CloudPlaceholder)
                ExcludeCloud(root, initialAttributes);
            else
            {
                using var rootChain = DirectoryReadLease.Acquire(root, ct);
                rootIdentity = NativeMethods.GetInfo(rootChain.RootHandle, root).Identity;
                rootId = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(rootIdentity.VolumeId + ":" + rootIdentity.FileId)).AsSpan(0, 16));
                Report(root, force: true);
                await VisitDirectoryAsync(root).ConfigureAwait(false);
            }
        }
        catch (CloudPlaceholderException cloud) { ExcludeCloud(cloud.EntryPath, cloud.Attributes); }
        catch (Exception ex) when (IsFileError(ex)) { errors.Add($"{root}: {ex.Message}"); }
        ct.ThrowIfCancellationRequested();
        Report(null, force: true);
        return new(files.ToImmutable(), errors.ToImmutable(), exclusions.ToImmutable(), errors.Count == 0 && contentsComplete, rootIdentity)
        { Warnings = warnings.ToImmutable(), CloudExclusions = cloudExclusions.ToImmutable(), Directories = directories.ToImmutable() };

        void ExcludeCloud(string path, FileAttributes attributes)
        {
            const string reason = "Placeholder cloud/offline: chưa được sao lưu; không mở, không đọc hoặc hydrate nội dung.";
            contentsComplete = false;
            cloudExclusions.Add(new(Path.GetRelativePath(root, path), (attributes & FileAttributes.Directory) != 0, attributes, reason));
            exclusions.Add($"{path}: {reason}");
        }

        async Task VisitDirectoryAsync(string directory)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var initial = File.GetAttributes(directory);
                if (EntryClassifier.Classify(initial) == EntryKind.CloudPlaceholder)
                {
                    ExcludeCloud(directory, initial);
                    return;
                }
                using var directoryHandle = NativeMethods.OpenMetadata(directory, stable: true);
                var info = NativeMethods.GetInfo(directoryHandle, directory);
                var attributes = (FileAttributes)info.Attributes;
                if (EntryClassifier.Classify(attributes) == EntryKind.CloudPlaceholder)
                {
                    ExcludeCloud(directory, attributes);
                    return;
                }
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    exclusions.Add($"{directory}: không đi theo reparse point.");
                    return;
                }
                if ((attributes & FileAttributes.Directory) == 0)
                    throw new IOException("Đường dẫn thư mục đã thay đổi loại; cần quét lại.");
                if (!string.Equals(directory, root, StringComparison.OrdinalIgnoreCase))
                    directories.Add(Path.GetRelativePath(root, directory));
                NativeMethods.RejectCaseSensitive(directoryHandle, directory);
                if (Path.GetFileName(directory).Equals(".smartbackup", StringComparison.OrdinalIgnoreCase))
                {
                    // Kiểm tra marker khi đã giữ handle nofollow của thư mục, chặn thay bằng junction.
                    var validOwner = false;
                    try { validOwner = await HasValidOwnerAsync(directory, ct).ConfigureAwait(false); }
                    catch (Exception ex) when (IsFileError(ex))
                    {
                        errors.Add($"{Path.Combine(directory, "owner.json")}: {ex.Message}");
                    }
                    if (validOwner)
                    {
                        exclusions.Add($"{directory}: vùng quản lý có owner.json hợp lệ.");
                        return;
                    }
                    warnings.Add($"{directory}: thiếu/sai owner.json; quét như dữ liệu người dùng, không nhận là vùng nội bộ.");
                }
                // Giữ handle cha suốt vòng duyệt; không cho đổi tên/xóa thư mục đang xét.
                var options = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = false, AttributesToSkip = 0 };
                foreach (var path in Directory.EnumerateFileSystemEntries(directory, "*", options))
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        var entryAttributes = File.GetAttributes(path);
                        if (EntryClassifier.Classify(entryAttributes) == EntryKind.CloudPlaceholder)
                        {
                            ExcludeCloud(path, entryAttributes);
                            continue;
                        }
                        if ((entryAttributes & FileAttributes.ReparsePoint) != 0)
                        {
                            exclusions.Add($"{path}: không đi theo reparse point.");
                            continue;
                        }
                        if ((entryAttributes & FileAttributes.Directory) != 0)
                        {
                            await VisitDirectoryAsync(path).ConfigureAwait(false);
                        }
                        else
                            await ReadFileAsync(path).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (IsFileError(ex)) { errors.Add($"{path}: {ex.Message}"); }
                }
            }
            catch (Exception ex) when (IsFileError(ex)) { errors.Add($"{directory}: {ex.Message}"); }
        }

        async Task ReadFileAsync(string path)
        {
            using var metadata = NativeMethods.OpenMetadata(path, stable: true);
            var info = NativeMethods.GetInfo(metadata, path);
            var attributes = (FileAttributes)info.Attributes;
            if (EntryClassifier.Classify(attributes) == EntryKind.CloudPlaceholder)
            {
                ExcludeCloud(path, attributes);
                return;
            }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                exclusions.Add($"{path}: reparse point thay đổi trong lúc quét, không đọc nội dung.");
                return;
            }
            var reasons = ImmutableArray.CreateBuilder<string>();
            if (info.NumberOfLinks > 1)
                reasons.Add("File có hard link bổ sung; không hỗ trợ Move.");
            if ((attributes & FileAttributes.Encrypted) != 0)
                reasons.Add("File EFS; chưa bảo toàn metadata mã hóa, không hỗ trợ Move.");
            var offline = ((uint)attributes & (0x1000 | 0x40000 | 0x400000)) != 0;
            ContentKey? key = null;
            if (offline)
            {
                reasons.Add("Offline/cloud placeholder; không mở để hash hoặc hydrate.");
                exclusions.Add($"{path}: chỉ đọc metadata offline/cloud, không đọc nội dung.");
                contentsComplete = false;
            }
            else if (shouldHashLength is null || shouldHashLength(info.Length))
            {
                if (NativeMethods.HasAlternateDataStreams(path))
                    reasons.Add("File có ADS; chỉ hash luồng chính, không hỗ trợ Move.");
                using var data = NativeMethods.OpenData(path);
                var current = NativeMethods.GetInfo(data, path);
                if (current.Identity != info.Identity || current.Length != info.Length || current.LastWriteUtc != info.LastWriteUtc ||
                    (current.Attributes & (0x1000 | 0x40000 | 0x400000 | (uint)FileAttributes.ReparsePoint)) != 0)
                    throw new IOException("File đã thay đổi hoặc trở thành placeholder; cần quét lại.");
                await using var stream = new FileStream(data, FileAccess.Read, 64 * 1024, isAsync: true);
                await using var observed = new ProgressReadStream(stream, count =>
                {
                    bytesRead += count;
                    Report(path);
                });
                key = await contentHasher.ComputeAsync(observed, ct).ConfigureAwait(false);
                var after = NativeMethods.GetInfo(data, path);
                if (after.Identity != info.Identity || after.Length != info.Length || after.LastWriteUtc != info.LastWriteUtc || key.Length != info.Length)
                    throw new IOException("File thay đổi trong lúc đọc; không giữ hash dở, cần quét lại.");
            }
            files.Add(new(rootId, Path.GetRelativePath(root, path), info.Identity.VolumeId, info.Identity.FileId,
                info.Length, info.LastWriteUtc, attributes, key, reasons.Count == 0)
            { MoveBlockReasons = reasons.ToImmutable() });
            if (reasons.Count > 0)
                warnings.Add($"{path}: {string.Join(" ", reasons)}");
            Report(path);
        }

        void Report(string? path, bool force = false)
        {
            if (progress is null || (!force && watch.Elapsed - lastProgress < TimeSpan.FromMilliseconds(100)))
                return;
            lastProgress = watch.Elapsed;
            progress.Report(new("Đang quét chỉ đọc", files.Count, null, bytesRead, 0,
                path is null ? null : Path.GetRelativePath(root, path)));
        }
    }

    private static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private static async Task<bool> HasValidOwnerAsync(string directory, CancellationToken ct)
    {
        var marker = Path.Combine(directory, "owner.json");
        if (!File.Exists(marker))
            return false;
        if (((uint)File.GetAttributes(marker) & ((uint)FileAttributes.ReparsePoint | 0x1000 | 0x40000 | 0x400000)) != 0)
            return false;
        using var handle = NativeMethods.OpenData(marker);
        var info = NativeMethods.GetInfo(handle, marker);
        if ((info.Attributes & ((uint)FileAttributes.ReparsePoint | 0x1000 | 0x40000 | 0x400000)) != 0 || info.Length > 16 * 1024)
            return false;
        await using var stream = new FileStream(handle, FileAccess.Read, 4096, isAsync: true);
        try
        {
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            var value = json.RootElement;
            return value.ValueKind == JsonValueKind.Object &&
                value.TryGetProperty("StoreId", out var id) && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var storeId) && storeId != Guid.Empty &&
                value.TryGetProperty("SchemaVersion", out var schema) && schema.ValueKind == JsonValueKind.Number && schema.TryGetInt32(out var version) && version == 1 &&
                value.TryGetProperty("CreatedUtc", out var time) && time.ValueKind == JsonValueKind.String && time.TryGetDateTimeOffset(out var created) && created.Offset == TimeSpan.Zero &&
                value.TryGetProperty("MachineName", out var machine) && machine.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(machine.GetString());
        }
        catch (JsonException) { return false; }
    }
}

internal sealed class ProgressReadStream(Stream inner, Action<int> report) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => inner.Length;
    public override long Position { get => inner.Position; set => inner.Position = value; }
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var count = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        report(count);
        return count;
    }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void Flush() => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
