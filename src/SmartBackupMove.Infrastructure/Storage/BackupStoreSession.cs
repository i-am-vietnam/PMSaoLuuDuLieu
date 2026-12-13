using System.Text.Json;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Windows;
using SmartBackupMove.Core.Models;
using Microsoft.Win32.SafeHandles;

namespace SmartBackupMove.Infrastructure.Storage;

public sealed record StoreOwner(Guid StoreId, int SchemaVersion, DateTimeOffset CreatedUtc, string MachineName);

public sealed class BackupStoreSession : IDisposable, IAsyncDisposable
{
    private readonly List<IDisposable> resources = [];
    private readonly HashSet<string> protectedFiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim gate = new(1);
    private bool disposed;
    private BackupStoreSession() { }
    public string StorePath { get; private set; } = "";
    internal string DestinationRoot { get; private set; } = "";
    internal FileIdentity DestinationIdentity { get; private set; } = new("", "");
    public StoreOwner Owner { get; private set; } = new(Guid.Empty, 0, default, "");
    public static Task<BackupStoreSession> OpenForBackupAsync(string destinationRoot, CancellationToken cancellationToken) =>
        Task.Run(() => Open(destinationRoot, cancellationToken), cancellationToken);
    internal static Task<BackupStoreSession> OpenForRecoveryAsync(string destinationRoot,FileIdentity expectedIdentity,CancellationToken ct) =>
        Task.Run(()=>Open(destinationRoot,ct,allowCreate:false,expectedIdentity),ct);

    private static BackupStoreSession Open(string destinationRoot, CancellationToken ct,bool allowCreate=true,FileIdentity? expectedIdentity=null)
    {
        var session = new BackupStoreSession();
        try
        {
            var root = WindowsPathGuard.Normalize(destinationRoot);
            var rootLease = DirectoryReadLease.Acquire(root, ct);
            session.resources.Add(rootLease);
            session.DestinationRoot = root;
            session.DestinationIdentity = NativeMethods.GetInfo(rootLease.RootHandle, root).Identity;
            // Lease giữ root ổn định; từ chối thay volume/root trước cả writer.lock/migration.
            if(expectedIdentity is not null && session.DestinationIdentity!=expectedIdentity)
                throw new IOException("Volume/root đã đổi sau Inspect; không ghi kho thay thế.");
            session.StorePath = Path.Combine(root, ".smartbackup");
            var created = !Path.Exists(session.StorePath);
            if(created && !allowCreate) throw new IOException("Không có kho để đối soát; không tạo kho trong recovery.");
            if (created) NativeMethods.CreateNewDirectory(session.StorePath);
            session.resources.Add(DirectoryReadLease.Acquire(session.StorePath, ct));
            var marker = Path.Combine(session.StorePath, "owner.json");
            if (created)
            {
                session.Owner = new(Guid.NewGuid(), 1, DateTimeOffset.UtcNow, Environment.MachineName);
                using var output = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                JsonSerializer.Serialize(output, session.Owner);
                output.Flush(flushToDisk: true);
            }
            if (!File.Exists(marker)) throw new IOException(".smartbackup thiếu owner.json; từ chối nhận kho hoặc ghi đè.");
            RejectSpecialFile(marker);
            var markerMetadata = OpenRegularMetadata(marker,mutable:false);
            session.resources.Add(markerMetadata);
            var ownerHandle = NativeMethods.OpenData(marker);
            using (var stream = new FileStream(ownerHandle, FileAccess.Read, 4096, isAsync: true))
            {
                session.Owner = ReadOwner(stream);
            }
            var lockPath = Path.Combine(session.StorePath, "writer.lock");
            if (Path.Exists(lockPath)) RejectSpecialFile(lockPath);
            try
            {
                var writer = NativeMethods.OpenWriterLock(lockPath);
                session.resources.Add(writer);
                var info = NativeMethods.GetInfo(writer, lockPath);
                if (EntryClassifier.Classify((FileAttributes)info.Attributes) != EntryKind.File || info.NumberOfLinks != 1)
                    throw new IOException("writer.lock là file đặc biệt, từ chối mở kho.");
            }
            catch (IOException ex) { throw new IOException("Không lấy được writer.lock; có writer khác hoặc khóa không an toàn.", ex); }
            foreach (var name in new[] { "staging", "manifests" })
            {
                var directory = Path.Combine(session.StorePath, name);
                if (!Path.Exists(directory)) NativeMethods.CreateNewDirectory(directory);
                session.resources.Add(DirectoryReadLease.Acquire(directory, ct));
            }
            return session;
        }
        catch { session.Dispose(); throw; }
    }

    internal static StoreOwner ReadOwner(Stream stream)
    {
        try
        {
            if (stream.Length > 16 * 1024) throw new IOException("owner.json quá lớn.");
            using var json = JsonDocument.Parse(stream);
            var value = json.RootElement;
            if (value.ValueKind != JsonValueKind.Object ||
                !value.TryGetProperty("StoreId", out var id) || id.ValueKind != JsonValueKind.String || !id.TryGetGuid(out var storeId) || storeId == Guid.Empty ||
                !value.TryGetProperty("SchemaVersion", out var schema) || !schema.TryGetInt32(out var version) || version != 1 ||
                !value.TryGetProperty("CreatedUtc", out var time) || time.ValueKind != JsonValueKind.String || !time.TryGetDateTimeOffset(out var created) || created.Offset != TimeSpan.Zero ||
                !value.TryGetProperty("MachineName", out var machine) || machine.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(machine.GetString()))
                throw new IOException("owner.json không hợp lệ/không tương thích; không sửa hoặc ghi đè kho.");
            return new(storeId, version, created, machine.GetString()!);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        { throw new IOException("owner.json không hợp lệ; không sửa kho.", ex); }
    }

    internal static void RejectSpecialFile(string path)
    {
        using var handle = OpenRegularMetadata(path,mutable:true);
    }

    internal static SafeFileHandle OpenRegularMetadata(string path,bool mutable)
    {
        var attributes = File.GetAttributes(path);
        if (EntryClassifier.Classify(attributes) != EntryKind.File)
            throw new IOException($"{path}: không chấp nhận file reparse/cloud/thư mục.");
        var handle = mutable ? NativeMethods.OpenMutableMetadata(path) : NativeMethods.OpenMetadata(path,stable:true);
        try { RequireRegularFile(NativeMethods.GetInfo(handle,path),path); return handle; }
        catch { handle.Dispose(); throw; }
    }

    private static void RequireRegularFile(NativeMethods.HandleInfo info,string path)
    {
        if (EntryClassifier.Classify((FileAttributes)info.Attributes) != EntryKind.File || info.NumberOfLinks != 1)
            throw new IOException($"{path}: không chấp nhận file đặc biệt/hard link.");
    }

    internal string ProtectDatabaseFile(string name, bool create, Func<string,SafeFileHandle>? openMetadata = null)
    {
        var path = Path.Combine(StorePath, name);
        if (protectedFiles.Contains(path)) return path;
        if (!Path.Exists(path))
        {
            if (!create) return path;
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
        }
        RejectSpecialFile(path);
        var handle = (openMetadata ?? NativeMethods.OpenMutableMetadata)(path);
        try
        {
            RequireRegularFile(NativeMethods.GetInfo(handle,path),path);
            resources.Add(handle);
            protectedFiles.Add(path);
            return path;
        }
        catch { handle.Dispose(); throw; }
    }

    internal Task<T> RunAsync<T>(Func<T> action, CancellationToken ct) => Task.Run(() =>
    {
        gate.Wait(ct);
        try { ObjectDisposedException.ThrowIf(disposed, this); ct.ThrowIfCancellationRequested(); return action(); }
        finally { gate.Release(); }
    }, ct);

    internal void Own(IDisposable resource) => resources.Add(resource);

    internal Task<T> RunIoAsync<T>(Func<Task<T>> action, CancellationToken ct) => Task.Run(async () =>
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try { ObjectDisposedException.ThrowIf(disposed, this); ct.ThrowIfCancellationRequested(); return await action().ConfigureAwait(false); }
        finally { gate.Release(); }
    }, ct);

    public void Dispose()
    {
        gate.Wait();
        try
        {
            if (disposed) return;
            disposed = true;
            for (var i = resources.Count - 1; i >= 0; i--) resources[i].Dispose();
            resources.Clear();
        }
        finally { gate.Release(); }
    }

    public ValueTask DisposeAsync() => new(Task.Run(Dispose));
}
