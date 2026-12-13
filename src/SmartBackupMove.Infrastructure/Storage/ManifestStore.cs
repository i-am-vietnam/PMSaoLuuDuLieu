using SmartBackupMove.Core.Models;
using System.Text.Json;
using SmartBackupMove.Infrastructure.Windows;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Persistence;
using System.Text.Json.Serialization;

namespace SmartBackupMove.Infrastructure.Storage;

public sealed class ManifestStore(BackupStoreSession session)
{
    public Task<BackupManifest> ReadPartialAsync(Guid jobId,Guid publicationId,CancellationToken ct) => ReadCoreAsync(jobId,PartialName(jobId,publicationId),publicationId,ct);
    private readonly BackupStoreSession store = session;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented=true, MaxDepth=32, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow };

    // Reader độc lập: không mở session, writer.lock, SQLite hoặc tạo/sửa vùng quản lý.
    public static Task<BackupManifest> ReadFileAsync(string path,CancellationToken ct) => Task.Run(async ()=>
    {
        path=WindowsPathGuard.Normalize(path);
        using var parent=DirectoryReadLease.Acquire(Path.GetDirectoryName(path)!,ct);
        using var metadata=BackupStoreSession.OpenRegularMetadata(path,mutable:false);
        using var handle=NativeMethods.OpenData(path);
        await using var input=new FileStream(handle,FileAccess.Read,64*1024,isAsync:true);
        return await ReadDocumentAsync(input,ct).ConfigureAwait(false);
    },ct);

    public Task<string> PublishAsync(BackupManifest manifest,CancellationToken ct) => PublishCoreAsync(manifest,manifest.JobId+".json",false,ct);
    internal Task<string> PublishPartialAsync(BackupManifest manifest,CancellationToken ct) => PublishCoreAsync(manifest,PartialName(manifest.JobId,manifest.PublicationId ?? Guid.Empty),true,ct);
    private Task<string> PublishCoreAsync(BackupManifest manifest,string name,bool partial,CancellationToken ct) => store.RunIoAsync(async () =>
    {
        Validate(manifest,ct);
        if(manifest.IsPartial!=partial) throw new InvalidDataException("Sai loại manifest đầy đủ/phần đã commit.");
        if (manifest.DestinationRoot.Identity != store.DestinationIdentity ||
            !string.Equals(WindowsPathGuard.Normalize(manifest.DestinationRoot.DisplayPath),store.DestinationRoot,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Manifest không thuộc root đích của phiên kho.");
        var directory = Path.Combine(store.StorePath,"manifests");
        var final = Path.Combine(directory,name);
        if (Path.Exists(final)) throw new IOException("Manifest cuối đã tồn tại; không ghi đè.");
        var temporary = Path.Combine(directory,manifest.JobId + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using (var output = new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,64*1024,FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(output,manifest,Options,ct).ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
                output.Flush(flushToDisk:true);
            }
            ct.ThrowIfCancellationRequested();
            File.Move(temporary,final,overwrite:false);
            return final;
        }
        catch (UnauthorizedAccessException ex) { throw new IOException("Không ghi được manifest; giữ nguồn và khóa cleanup.",ex); }
        // File tạm dở được giữ để nhiệm vụ recovery xử lý; không tự xóa.
    },ct);
    public Task<BackupManifest> ReadAsync(Guid jobId,CancellationToken ct) => ReadCoreAsync(jobId,jobId+".json",null,ct);
    private Task<BackupManifest> ReadCoreAsync(Guid jobId,string name,Guid? publicationId,CancellationToken ct) => store.RunIoAsync(async () =>
    {
        var path = Path.Combine(store.StorePath,"manifests",name);
        try
        {
            SqliteBackupCatalog.RequireId(jobId);
            BackupStoreSession.RejectSpecialFile(path);
            using var metadata = BackupStoreSession.OpenRegularMetadata(path,mutable:false);
            using var handle = NativeMethods.OpenData(path);
            await using var input = new FileStream(handle,FileAccess.Read,64*1024,isAsync:true);
            var manifest=await ReadDocumentAsync(input,ct).ConfigureAwait(false);
            if (manifest.JobId != jobId) throw new InvalidDataException("JobId không khớp tên manifest.");
            if(manifest.IsPartial!=(publicationId is not null) || manifest.PublicationId!=publicationId)
                throw new InvalidDataException("PublicationId/loại manifest không khớp tên file.");
            return manifest;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException)
        { throw new InvalidDataException("Manifest không hợp lệ.",ex); }
    },ct);

    private static async Task<BackupManifest> ReadDocumentAsync(Stream input,CancellationToken ct)
    {
        try
        {
            if(input.Length>128L*1024*1024) throw new InvalidDataException("Manifest vượt giới hạn đọc an toàn 128 MiB.");
            using var json=await JsonDocument.ParseAsync(input,new JsonDocumentOptions{MaxDepth=32},ct).ConfigureAwait(false);
            RejectDuplicateProperties(json.RootElement,ct);
            foreach(var mapping in json.RootElement.GetProperty("Mappings").EnumerateArray())
            {
                var key=mapping.GetProperty("ContentKey"); _=key.GetProperty("Length").GetInt64(); _=key.GetProperty("Sha256Hex").GetString();
            }
            var manifest=json.Deserialize<BackupManifest>(Options) ?? throw new InvalidDataException("Manifest rỗng.");
            Validate(manifest,ct); return manifest;
        }
        catch(Exception ex) when(ex is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException)
        {throw new InvalidDataException("Manifest không hợp lệ.",ex);}
    }

    private static void Validate(BackupManifest manifest,CancellationToken ct)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(manifest);
            if (manifest.SchemaVersion is not (1 or 2) || !Enum.IsDefined(manifest.Mode) || manifest.CreatedUtc == default || manifest.CreatedUtc.Offset != TimeSpan.Zero ||
                manifest.Mappings.IsDefault || manifest.Errors.IsDefault)
                throw new InvalidDataException("Manifest thiếu trường/schema/chế độ/thời gian UTC hợp lệ.");
            if(manifest.SchemaVersion==2 && (!manifest.IsPartial || manifest.PublicationId is null || manifest.PublicationId==Guid.Empty || manifest.ScanComplete || manifest.Errors.IsEmpty) ||
                manifest.SchemaVersion==1 && (manifest.IsPartial || manifest.PublicationId is not null))
                throw new InvalidDataException("Manifest phần phải ghi rõ chưa đầy đủ, publication riêng và lỗi/giới hạn.");
            SqliteBackupCatalog.RequireId(manifest.JobId); SqliteBackupCatalog.RequireId(manifest.PlanId);
            _ = new ContentKey(0,manifest.PlanDigest);
            ArgumentNullException.ThrowIfNull(manifest.SourceRoot); ArgumentNullException.ThrowIfNull(manifest.DestinationRoot);
            SqliteBackupCatalog.ValidateRoot(manifest.SourceRoot); SqliteBackupCatalog.ValidateRoot(manifest.DestinationRoot);
            _ = WindowsPathGuard.Normalize(manifest.SourceRoot.DisplayPath); _ = WindowsPathGuard.Normalize(manifest.DestinationRoot.DisplayPath);
            var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<Guid>();
            var targets = new Dictionary<string,ContentKey>(StringComparer.OrdinalIgnoreCase);
            foreach (var mapping in manifest.Mappings)
            {
                ct.ThrowIfCancellationRequested();
                ArgumentNullException.ThrowIfNull(mapping);
                SqliteBackupCatalog.RequireId(mapping.MappingId);
                SqliteBackupCatalog.ValidateIdentity(mapping.SourceIdentity);
                ArgumentNullException.ThrowIfNull(mapping.ContentKey);
                _ = new ContentKey(mapping.ContentKey.Length,mapping.ContentKey.Sha256Hex);
                ArgumentException.ThrowIfNullOrWhiteSpace(mapping.OriginalMetadata);
                var source = ConflictPolicy.NormalizeRelativePath(mapping.SourceRelativePath);
                var target = SqliteBackupCatalog.ValidateDestinationPath(mapping.DestinationRelativePath);
                if (!Enum.IsDefined(mapping.Verification) || !sources.Add(source) || !ids.Add(mapping.MappingId))
                    throw new InvalidDataException("Manifest có mapping trùng hoặc trạng thái xác minh không hợp lệ.");
                if (targets.TryGetValue(target,out var key) && key != mapping.ContentKey)
                    throw new InvalidDataException("Một đường dẫn đích không thể chứa hai ContentKey khác nhau.");
                targets[target] = mapping.ContentKey;
            }
            RejectFileDirectoryCollisions(sources);
            RejectFileDirectoryCollisions(targets.Keys);
            if(manifest.OmittedSourceRelativePaths is { } omitted)
            {
                if(manifest.SchemaVersion!=2 || !manifest.IsPartial || omitted.IsDefault) throw new InvalidDataException("Danh sách đường thiếu chỉ hợp lệ trong manifest phần.");
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(var path in omitted)
                {
                    var normalized=ConflictPolicy.NormalizeRelativePath(path);
                    if(!seen.Add(normalized) || sources.Contains(normalized)) throw new InvalidDataException("Đường thiếu bị lặp hoặc đã có mapping.");
                }
            }
            if (manifest.Errors.Any(e => e is null)) throw new InvalidDataException("Danh sách lỗi có giá trị null.");
        }
        catch (ArgumentException ex) { throw new InvalidDataException("Manifest có trường hoặc đường dẫn không hợp lệ.",ex); }
    }

    private static string PartialName(Guid jobId,Guid publicationId)
    {SqliteBackupCatalog.RequireId(jobId); SqliteBackupCatalog.RequireId(publicationId); return jobId+".partial."+publicationId+".json";}

    private static void RejectFileDirectoryCollisions(IEnumerable<string> files)
    {
        var paths = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            for (var separator = path.IndexOf('\\'); separator >= 0; separator = path.IndexOf('\\',separator+1))
                if (paths.Contains(path[..separator]))
                    throw new InvalidDataException("Một đường dẫn không thể vừa là file vừa là thư mục chứa file khác.");
        }
    }

    private static void RejectDuplicateProperties(JsonElement value,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new InvalidDataException("Manifest có tên trường JSON lặp lại.");
                RejectDuplicateProperties(property.Value,ct);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) RejectDuplicateProperties(item,ct);
    }
}
