using SmartBackupMove.Core.Abstractions;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.Storage;
using Microsoft.Data.Sqlite;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using SmartBackupMove.Infrastructure.Windows;
using Microsoft.Win32.SafeHandles;

namespace SmartBackupMove.Infrastructure.Persistence;

public sealed partial class SqliteBackupCatalog : IBackupCatalog
{
    // Jobs stays outermost so each candidate uses the existing (JobId, WINDOWS_PATH) index.
    internal const string PreviousMappingSql = """
        SELECT m.MappingId FROM Jobs j CROSS JOIN SourceMappings m
          ON m.JobId=j.JobId AND m.SourceRelativePath=$path COLLATE WINDOWS_PATH
        WHERE m.SourceRootId=$root
          AND j.ManifestDurable=1 AND j.Status='BackupVerified'
        ORDER BY j.rowid DESC LIMIT 1;
        """;
    // Two ranges seek the existing (JobId, State) index and include unknown future states.
    internal const string UpdateJobMappingStatusSql = """
        UPDATE Jobs SET Status=CASE WHEN EXISTS(SELECT 1 FROM Operations WHERE JobId=$job AND State<'MappingCommitted')
          OR EXISTS(SELECT 1 FROM Operations WHERE JobId=$job AND State>'MappingCommitted')
        THEN 'Planned' ELSE 'MappingCommitted' END WHERE JobId=$job;
        """;
    internal SqliteDatabase Database { get; }
    private SqliteBackupCatalog(SqliteDatabase database) => Database = database;
    internal Task CheckpointAsync(CancellationToken ct) => Database.RunAsync(()=>
    {
        using var command=Database.Command("PRAGMA wal_checkpoint(TRUNCATE);");
        using var reader=command.ExecuteReader();
        if(!reader.Read() || reader.GetInt32(0)!=0) throw new IOException("SQLite chưa checkpoint được WAL vì còn reader/writer; giữ nguyên WAL và thử lại.");
        ct.ThrowIfCancellationRequested(); return true;
    },ct);
    public Task MarkLocationInvalidAsync(Guid locationId,CancellationToken ct) => Database.RunAsync(()=>
    {
        using var transaction=Database.Connection.BeginTransaction();
        if(Database.Execute("UPDATE ContentLocations SET State='Invalid' WHERE LocationId=$id;",transaction,("$id",locationId))!=1)
            throw new InvalidOperationException("Location không tồn tại để đánh dấu cần xem xét.");
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
    },ct);
    public Task MarkJobIncompleteAsync(Guid jobId,OperationState state,CancellationToken ct) => Database.RunAsync(() =>
    {
        if(state is not (OperationState.Failed or OperationState.Cancelled or OperationState.NeedsRescan or OperationState.NeedsRecovery or OperationState.Conflict))
            throw new ArgumentException("Job chưa hoàn tất cần trạng thái lỗi/hủy/đối soát rõ ràng.");
        using var transaction=Database.Connection.BeginTransaction();
        if(Database.Execute("UPDATE Jobs SET Status=$state,ManifestDurable=0 WHERE JobId=$id AND ManifestDurable=0;",transaction,("$state",state),("$id",jobId))!=1)
            throw new InvalidOperationException("Không được hạ trạng thái job đã hoàn tất hoặc không tồn tại.");
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
    },ct);

    public async Task PublishJobManifestAsync(BackupManifest manifest,CancellationToken ct)
    {
        var store=new ManifestStore(Database.Session);
        await store.PublishAsync(manifest,ct).ConfigureAwait(false);
        var read=await store.ReadAsync(manifest.JobId,ct).ConfigureAwait(false);
        if(JsonSerializer.Serialize(read)!=JsonSerializer.Serialize(manifest))
            throw new InvalidDataException("Manifest đọc lại khác bản đã công bố; không hoàn tất job.");
        var snapshot=await ReadAsync(ct).ConfigureAwait(false);
        var job=snapshot.Jobs.Single(j=>j.JobId==manifest.JobId);
        var mappings=snapshot.Mappings.Where(m=>m.JobId==job.JobId).OrderBy(m=>m.MappingId).ToArray();
        var supplied=read.Mappings.OrderBy(m=>m.MappingId).ToArray();
        var locations=snapshot.Locations.ToDictionary(l=>l.LocationId);
        if(!job.ScanComplete || !read.ScanComplete || !read.Errors.IsEmpty || job.PlanId!=read.PlanId || job.PlanDigest!=read.PlanDigest ||
            job.Mode!=read.Mode || snapshot.Roots.Single(r=>r.RootId==job.SourceRootId)!=read.SourceRoot ||
            snapshot.Roots.Single(r=>r.RootId==job.DestinationRootId)!=read.DestinationRoot || mappings.Length!=supplied.Length ||
            snapshot.Operations.Any(o=>o.JobId==job.JobId && o.State!=OperationState.MappingCommitted))
            throw new InvalidDataException("Manifest/job/mappings chưa đầy đủ hoặc không khớp catalog.");
        for(var i=0;i<mappings.Length;i++)
        {
            var m=mappings[i]; var s=supplied[i]; var location=locations[m.LocationId];
            if(m.MappingId!=s.MappingId || m.SourceRelativePath!=s.SourceRelativePath || m.SourceFileId!=s.SourceIdentity.FileId ||
                read.SourceRoot.Identity.VolumeId!=s.SourceIdentity.VolumeId || m.ContentKey!=s.ContentKey || m.OriginalMetadata!=s.OriginalMetadata ||
                location.State!=LocationState.Committed || location.DestinationRelativePath!=s.DestinationRelativePath || s.Verification!=VerificationState.BytesEqual)
                throw new InvalidDataException("Manifest mapping không khớp chứng cứ đã commit.");
        }
        await Database.RunAsync(() =>
        {
            using var transaction=Database.Connection.BeginTransaction();
            if(Convert.ToInt64(Database.Scalar("SELECT COUNT(*) FROM Operations WHERE JobId=$job AND State<>'MappingCommitted';",transaction,("$job",job.JobId)))!=0 ||
                Convert.ToInt64(Database.Scalar("SELECT COUNT(*) FROM SourceMappings WHERE JobId=$job;",transaction,("$job",job.JobId)))!=mappings.Length)
                throw new InvalidOperationException("Job đã đổi sau khi xuất manifest; không hoàn tất.");
            Database.Execute("UPDATE Operations SET State='BackupVerified' WHERE JobId=$job AND State='MappingCommitted';",transaction,("$job",job.JobId));
            if(Database.Execute("UPDATE Jobs SET Status='BackupVerified',ManifestDurable=1,RecoveryResolved=1 WHERE JobId=$job AND ManifestDurable=0;",transaction,("$job",job.JobId))!=1)
                throw new InvalidOperationException("Job đã hoàn tất hoặc không tồn tại.");
            ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
        },ct).ConfigureAwait(false);
    }
    public static async Task<SqliteBackupCatalog> OpenAsync(BackupStoreSession session, CancellationToken ct) =>
        new(await SqliteDatabase.OpenAsync(session, ct).ConfigureAwait(false));

    public Task CreateJobAsync(CatalogRoot source, CatalogRoot destination, CatalogJob job, CancellationToken ct) => Database.RunAsync(() =>
    {
        ValidateRoot(source); ValidateRoot(destination);
        RequireId(job.JobId); RequireId(job.PlanId); _ = new ContentKey(0, job.PlanDigest);
        if (job.SourceRootId != source.RootId || job.DestinationRootId != destination.RootId || source.RootId == destination.RootId ||
            job.Status != OperationState.Planned || !Enum.IsDefined(job.Mode) || job.CreatedUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("Job/root/trạng thái ban đầu không hợp lệ.");
        using var transaction = Database.Connection.BeginTransaction();
        AddRoot(source); AddRoot(destination);
        Database.Execute("""
            INSERT INTO Jobs(JobId,PlanId,PlanDigest,SourceRootId,DestinationRootId,Mode,Status,ScanComplete,CreatedUtc)
            VALUES($id,$plan,$digest,$source,$destination,$mode,'Planned',$complete,$created);
            """, transaction, ("$id",job.JobId),("$plan",job.PlanId),("$digest",job.PlanDigest),("$source",source.RootId),
            ("$destination",destination.RootId),("$mode",(int)job.Mode),("$complete",job.ScanComplete ? 1 : 0),("$created",job.CreatedUtc));
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;

        void AddRoot(CatalogRoot root)
        {
            Database.Execute("INSERT INTO Roots VALUES($id,$path,$volume,$file,$fs,$cap) ON CONFLICT(RootId) DO NOTHING;", transaction,
                ("$id",root.RootId),("$path",root.DisplayPath),("$volume",root.Identity.VolumeId),("$file",root.Identity.FileId),("$fs",root.FileSystem),("$cap",root.Capabilities));
            if (Convert.ToInt64(Database.Scalar("SELECT COUNT(*) FROM Roots WHERE RootId=$id AND DisplayPath=$path AND VolumeId=$volume AND RootFileId=$file AND FileSystem=$fs AND Capabilities=$cap;",
                transaction,("$id",root.RootId),("$path",root.DisplayPath),("$volume",root.Identity.VolumeId),("$file",root.Identity.FileId),("$fs",root.FileSystem),("$cap",root.Capabilities))) != 1)
                throw new InvalidOperationException("RootId đã có metadata khác; cần đối soát.");
        }
    }, ct);

    public Task CommitMappingAsync(ContentLocation location, SourceMapping mapping, Guid operationId, CancellationToken ct) => Database.RunAsync(() =>
    {
        RequireId(location.LocationId); RequireId(mapping.MappingId); RequireId(operationId);
        ValidateIdentity(location.Identity);
        var targetPath = ValidateDestinationPath(location.DestinationRelativePath);
        var sourcePath = ConflictPolicy.NormalizeRelativePath(mapping.SourceRelativePath);
        if (location.State != LocationState.Committed || location.VerifiedUtc.Offset != TimeSpan.Zero ||
            mapping.LocationId != location.LocationId || mapping.ContentKey != location.ContentKey)
            throw new InvalidOperationException("Mapping chỉ được trỏ location đã commit với đúng ContentKey/identity.");
        ArgumentException.ThrowIfNullOrWhiteSpace(mapping.SourceFileId);
        ArgumentException.ThrowIfNullOrWhiteSpace(mapping.OriginalMetadata);
        using var transaction = Database.Connection.BeginTransaction();
        var priorText=Database.Scalar(PreviousMappingSql,transaction,("$root",mapping.SourceRootId),("$path",sourcePath)) as string;
        var previous=priorText is null ? (Guid?)null : Guid.Parse(priorText);
        if(mapping.PreviousMappingId!=previous) throw new InvalidOperationException("Baseline đã đổi hoặc PreviousMappingId khác root/path; cần quét lại.");
        Database.Execute("""
            INSERT INTO ContentLocations(LocationId,DestinationRootId,Length,Sha256,DestinationRelativePath,VolumeId,FileId,VerifiedUtc,State) VALUES($id,$root,$length,$hash,$path,$volume,$file,$verified,'Committed')
            ON CONFLICT(LocationId) DO NOTHING;
            """,transaction,("$id",location.LocationId),("$root",location.DestinationRootId),("$length",location.ContentKey.Length),
            ("$hash",location.ContentKey.Sha256Hex),("$path",targetPath),("$volume",location.Identity.VolumeId),("$file",location.Identity.FileId),("$verified",location.VerifiedUtc));
        if (Convert.ToInt64(Database.Scalar("""
            SELECT COUNT(*) FROM ContentLocations WHERE LocationId=$id AND DestinationRootId=$root AND Length=$length AND Sha256=$hash
            AND DestinationRelativePath=$path COLLATE WINDOWS_PATH AND VolumeId=$volume AND FileId=$file AND State='Committed';
            """,transaction,("$id",location.LocationId),("$root",location.DestinationRootId),("$length",location.ContentKey.Length),
            ("$hash",location.ContentKey.Sha256Hex),("$path",targetPath),("$volume",location.Identity.VolumeId),("$file",location.Identity.FileId))) != 1)
            throw new InvalidOperationException("LocationId cũ không khớp chứng cứ mới.");
        Database.Execute("INSERT INTO SourceMappings VALUES($id,$job,$root,$path,$file,$length,$hash,$location,$metadata,$previous,$operation);",transaction,
            ("$id",mapping.MappingId),("$job",mapping.JobId),("$root",mapping.SourceRootId),("$path",sourcePath),("$file",mapping.SourceFileId),
            ("$length",mapping.ContentKey.Length),("$hash",mapping.ContentKey.Sha256Hex),("$location",mapping.LocationId),
            ("$metadata",mapping.OriginalMetadata),("$previous",mapping.PreviousMappingId),("$operation",operationId));
        if (Database.Execute("UPDATE Operations SET State='MappingCommitted' WHERE OperationId=$operation AND JobId=$job AND State IN ('ExistingVerified','FileCommitted');",
            transaction,("$operation",operationId),("$job",mapping.JobId)) != 1)
            throw new InvalidOperationException("Operation chưa xác minh hoặc khác job.");
        Database.Execute(UpdateJobMappingStatusSql,transaction,("$job",mapping.JobId));
        ct.ThrowIfCancellationRequested(); transaction.Commit(); return true;
    }, ct);

    public Task<CatalogSnapshot> ReadAsync(CancellationToken ct) => Database.RunAsync(()=>ReadSnapshot(Database.Connection,ct),ct);

    public static Task<CatalogSnapshot?> ReadForPreviewAsync(string destinationRoot,CancellationToken ct) => ReadReadOnlyAsync(destinationRoot,false,ct);
    internal static Task<CatalogSnapshot?> ReadForInspectionAsync(string destinationRoot,CancellationToken ct) => ReadReadOnlyAsync(destinationRoot,true,ct);
    private static Task<CatalogSnapshot?> ReadReadOnlyAsync(string destinationRoot,bool inspection,CancellationToken ct) => Task.Run(() =>
    {
        var store=Path.Combine(destinationRoot,".smartbackup");
        if(!Path.Exists(store)) return null;
        using var lease=DirectoryReadLease.Acquire(store,ct);
        var handles=new List<SafeFileHandle>();
        try
        {
            var owner=Path.Combine(store,"owner.json");
            handles.Add(BackupStoreSession.OpenRegularMetadata(owner,mutable:false));
            using(var input=new FileStream(NativeMethods.OpenData(owner),FileAccess.Read)) _=BackupStoreSession.ReadOwner(input);
            var path=Path.Combine(store,"catalog.db");
            if(!Path.Exists(path)) return null;
            var writer=Path.Combine(store,"writer.lock");
            handles.Add(BackupStoreSession.OpenRegularMetadata(writer,mutable:false));
            handles.Add(NativeMethods.OpenData(writer)); // Không tạo lock; giữ reader để chặn writer mới trong snapshot.
            var hasWal=false;
            foreach(var name in new[]{"catalog.db","catalog.db-wal","catalog.db-shm","catalog.db-journal"})
                if(Path.Exists(Path.Combine(store,name)))
                {
                    var sidecar=Path.Combine(store,name);
                    var handle=BackupStoreSession.OpenRegularMetadata(sidecar,mutable:false); handles.Add(handle);
                    var nonempty=NativeMethods.GetInfo(handle,sidecar).Length>0;
                    if(name=="catalog.db-wal" && nonempty) hasWal=true;
                    if(nonempty && (name=="catalog.db-journal" || name=="catalog.db-wal" && !inspection))
                        throw new IOException("Catalog còn WAL/journal chưa đối soát; xem trước không checkpoint hoặc sửa kho.");
                }
            // immutable chỉ an toàn khi đã giữ DB/sidecars không cho ghi và không có WAL/journal chưa áp dụng.
            using var inspectionCopy=hasWal ? InspectionCatalogCopy.Create(path,ct) : null;
            var uri=inspectionCopy?.DatabasePath ?? new Uri(Path.GetFullPath(path)).AbsoluteUri+"?immutable=1";
            using var connection=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=uri,Pooling=false,Mode=inspectionCopy is null ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,DefaultTimeout=2}.ToString());
            connection.Open(); connection.CreateCollation("WINDOWS_PATH",StringComparer.OrdinalIgnoreCase.Compare);
            inspectionCopy?.ValidateWithSqlite(connection);
            using(var query=connection.CreateCommand())
            {
                query.CommandText="PRAGMA query_only=ON;"; query.ExecuteNonQuery();
                query.CommandText="SELECT Version FROM SchemaInfo;";
                if(Convert.ToInt32(query.ExecuteScalar()) is not (2 or 3 or 4)) throw new IOException("Catalog chưa ở schema hỗ trợ 2/3/4; xem trước không migrate hoặc sửa kho.");
            }
            return ReadSnapshot(connection,ct);
        }
        finally {for(var i=handles.Count-1;i>=0;i--) handles[i].Dispose();}
    },ct);

    private static CatalogSnapshot ReadSnapshot(SqliteConnection connection,CancellationToken ct)
    {
        using var transaction = connection.BeginTransaction(deferred: true);
        using var versionCommand=connection.CreateCommand(); versionCommand.Transaction=transaction; versionCommand.CommandText="SELECT Version FROM SchemaInfo;";
        var version=Convert.ToInt32(versionCommand.ExecuteScalar());
        var snapshot = new CatalogSnapshot(
            Query("SELECT * FROM Roots ORDER BY RootId", r => new CatalogRoot(Id(r,0),r.GetString(1),new(r.GetString(2),r.GetString(3)),r.GetString(4),r.GetString(5))),
            Query("SELECT JobId,PlanId,PlanDigest,SourceRootId,DestinationRootId,Mode,Status,ScanComplete,CreatedUtc,ManifestDurable,rowid,"+(version>=3 ? "RecoveryResolved,PartialManifestId" : "0,NULL")+" FROM Jobs ORDER BY rowid", r => new CatalogJob(Id(r,0),Id(r,1),r.GetString(2),Id(r,3),Id(r,4),(BackupMode)r.GetInt32(5),State(r,6),r.GetBoolean(7),Time(r,8)) {ManifestDurable=r.GetBoolean(9),CatalogSequence=r.GetInt64(10),RecoveryResolved=r.GetBoolean(9)||r.GetBoolean(11),PartialManifestId=r.IsDBNull(12) ? null : Id(r,12)}),
            Query("SELECT LocationId,DestinationRootId,Length,Sha256,DestinationRelativePath,VolumeId,FileId,VerifiedUtc,State,"+(version>=3 ? "RecoveryAcknowledged" : "0")+" FROM ContentLocations ORDER BY DestinationRelativePath COLLATE BINARY", r => new ContentLocation(Id(r,0),Id(r,1),new(r.GetInt64(2),r.GetString(3)),r.GetString(4),new(r.GetString(5),r.GetString(6)),Time(r,7),Enum.Parse<LocationState>(r.GetString(8))){RecoveryAcknowledged=r.GetBoolean(9)}),
            Query("SELECT * FROM SourceMappings ORDER BY SourceRelativePath COLLATE BINARY", r => new SourceMapping(Id(r,0),Id(r,1),Id(r,2),r.GetString(3),r.GetString(4),new(r.GetInt64(5),r.GetString(6)),Id(r,7),r.GetString(8),r.IsDBNull(9) ? null : Id(r,9))),
            Query("SELECT OperationId,JobId,SourceRelativePath,Action,State,StagingRelativePath,FinalRelativePath,ExpectedVolumeId,ExpectedFileId,ErrorCode,"+(version>=3 ? "ExpectedLength,ExpectedSha256,SourceMetadata,StagingVolumeId,StagingFileId,PreviousMappingId,Resolution" : "NULL,NULL,NULL,NULL,NULL,NULL,'Pending'")+" FROM Operations ORDER BY OperationId", r => new JournalOperation(Id(r,0),Id(r,1),r.GetString(2),Enum.Parse<ActionKind>(r.GetString(3)),State(r,4),Text(r,5),Text(r,6),new(r.GetString(7),r.GetString(8)),Text(r,9))
                {ExpectedContentKey=r.IsDBNull(10) ? null : new(r.GetInt64(10),r.GetString(11)),OriginalMetadata=Text(r,12),StagingIdentity=r.IsDBNull(13) ? null : new(r.GetString(13),r.GetString(14)),PreviousMappingId=r.IsDBNull(15) ? null : Id(r,15),Resolution=r.GetString(16)}),
            Query("SELECT OperationId,MappingId,OriginalRelativePath,QuarantinePath,SourceVolumeId,SourceFileId,State,ConfirmedUtc,VerifiedUtc,"+(version>=4 ? "UndoRelativePath,ErrorCode,UndoConfirmedUtc" : "NULL,NULL,NULL")+" FROM CleanupOperations ORDER BY OperationId", r => new CleanupOperation(Id(r,0),Id(r,1),r.GetString(2),r.GetString(3),new(r.GetString(4),r.GetString(5)),State(r,6),Time(r,7),r.IsDBNull(8) ? null : Time(r,8)){UndoRelativePath=Text(r,9),ErrorCode=Text(r,10),UndoConfirmedUtc=r.IsDBNull(11) ? null : Time(r,11)}));
        transaction.Commit(); return snapshot;

        ImmutableArray<T> Query<T>(string sql, Func<SqliteDataReader,T> map)
        {
            using var command = connection.CreateCommand();
            command.CommandText=sql; command.Transaction=transaction;
            using var reader = command.ExecuteReader();
            var values = ImmutableArray.CreateBuilder<T>();
            while (reader.Read()) { ct.ThrowIfCancellationRequested(); values.Add(map(reader)); }
            return values.ToImmutable();
        }
    }

    internal static void RequireId(Guid id) { if (id == Guid.Empty) throw new ArgumentException("GUID không được rỗng."); }
    internal static void ValidateIdentity(FileIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(identity.VolumeId); ArgumentException.ThrowIfNullOrWhiteSpace(identity.FileId);
    }
    internal static void ValidateRoot(CatalogRoot root)
    {
        RequireId(root.RootId); ValidateIdentity(root.Identity);
        ArgumentException.ThrowIfNullOrWhiteSpace(root.DisplayPath); ArgumentException.ThrowIfNullOrWhiteSpace(root.FileSystem);
        ArgumentNullException.ThrowIfNull(root.Capabilities);
    }
    internal static string ValidateDestinationPath(string path)
    {
        var normalized = ConflictPolicy.NormalizeRelativePath(path);
        if (normalized.Split('\\')[0].Equals(".smartbackup",StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Vùng quản lý/staging không phải nội dung đã commit.");
        return normalized;
    }
    private static Guid Id(SqliteDataReader r, int i) => Guid.Parse(r.GetString(i));
    private static OperationState State(SqliteDataReader r, int i) => Enum.Parse<OperationState>(r.GetString(i));
    private static string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static DateTimeOffset Time(SqliteDataReader r, int i) => DateTimeOffset.Parse(r.GetString(i),CultureInfo.InvariantCulture);
}
