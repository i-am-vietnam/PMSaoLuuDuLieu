using Microsoft.Data.Sqlite;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class CatalogRecoveryTests
{
    [Fact]
    public async Task MultipleLocationsWithSameContentKey_ArePersistedAcrossReopen()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "destination");
        Guid jobId;
        using (var session = await BackupStoreSession.OpenForBackupAsync(root, CancellationToken.None))
        {
            var catalog = await SqliteBackupCatalog.OpenAsync(session, CancellationToken.None);
            var data = await CreateJob(catalog, root);
            jobId = data.Job.JobId;
            foreach (var name in new[] { "one", "two" })
            {
                var operation = await ExistingOperation(catalog, data.Job, name);
                var location = Location(data.Destination.RootId, name);
                await catalog.CommitMappingAsync(location, Mapping(data.Job, name) with { LocationId = location.LocationId }, operation.OperationId, CancellationToken.None);
            }
        }
        using var reopened = await BackupStoreSession.OpenForBackupAsync(root, CancellationToken.None);
        var read = await (await SqliteBackupCatalog.OpenAsync(reopened, CancellationToken.None)).ReadAsync(CancellationToken.None);
        Assert.Equal(jobId, Assert.Single(read.Jobs).JobId);
        Assert.Equal(2, read.Locations.Length);
        Assert.Equal(read.Locations[0].ContentKey, read.Locations[1].ContentKey);
        Assert.Equal(2, read.Mappings.Length);
        Assert.All(read.Operations, op => Assert.Equal(OperationState.MappingCommitted, op.State));
    }

    [Fact]
    public async Task FailedTransaction_DoesNotLeaveLocationOrMappingOrAdvancedJournal()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root, CancellationToken.None);
        var catalog = await SqliteBackupCatalog.OpenAsync(session, CancellationToken.None);
        var data = await CreateJob(catalog, root);
        var operation = await ExistingOperation(catalog, data.Job, "one");
        var location = Location(data.Destination.RootId, "one");
        var mapping = Mapping(data.Job, "one") with { LocationId = location.LocationId };
        await catalog.CommitMappingAsync(location, mapping, operation.OperationId, CancellationToken.None);
        var second = await ExistingOperation(catalog, data.Job, "two");
        var otherLocation = Location(data.Destination.RootId, "two");
        await Assert.ThrowsAsync<SqliteException>(() => catalog.CommitMappingAsync(otherLocation,
            mapping with { SourceRelativePath = "two", LocationId = otherLocation.LocationId }, second.OperationId, CancellationToken.None));
        var read = await catalog.ReadAsync(CancellationToken.None);
        Assert.Single(read.Locations);
        Assert.Single(read.Mappings);
        Assert.Equal(OperationState.ExistingVerified, Assert.Single(read.Operations, op => op.OperationId == second.OperationId).State);
    }

    [Fact]
    public async Task MappingToInvalidLocation_IsRejected()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root, CancellationToken.None);
        var catalog = await SqliteBackupCatalog.OpenAsync(session, CancellationToken.None);
        var data = await CreateJob(catalog, root);
        var op = await ExistingOperation(catalog, data.Job, "one");
        var location = Location(data.Destination.RootId, "one") with { State = LocationState.Invalid };
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.CommitMappingAsync(location,
            Mapping(data.Job, "one") with { LocationId = location.LocationId }, op.OperationId, CancellationToken.None));
        Assert.Empty((await catalog.ReadAsync(CancellationToken.None)).Mappings);
    }

    [Fact]
    public async Task PragmasForeignKeysAndNonUniqueContentIndex_AreReallyEnabled()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root, CancellationToken.None);
        var catalog = await SqliteBackupCatalog.OpenAsync(session, CancellationToken.None);
        using var connection = OpenRaw(session.StorePath);
        Assert.Equal("wal", Scalar(connection, "PRAGMA journal_mode;"));
        // FULL và foreign_keys là cấu hình từng connection; kiểm connection sản phẩm bằng diagnostics read-only.
        var diagnostics = await CatalogDiagnostics.ReadAsync(catalog, CancellationToken.None);
        Assert.Equal(1L, diagnostics.ForeignKeys);
        Assert.Equal(2L, diagnostics.Synchronous);
        Assert.Equal("wal", diagnostics.JournalMode);
        Assert.Equal(0L, Scalar(connection, "SELECT [unique] FROM pragma_index_list('ContentLocations') WHERE name='IX_ContentLocations_Content';"));
        Assert.Equal(6L, Scalar(connection, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('Jobs','Roots','ContentLocations','SourceMappings','Operations','CleanupOperations');"));
        var fk = Assert.Throws<SqliteException>(() => Execute(connection, "PRAGMA foreign_keys=ON; INSERT INTO Jobs(JobId,PlanId,PlanDigest,SourceRootId,DestinationRootId,Mode,Status,ScanComplete,CreatedUtc,ManifestDurable) VALUES('bad','p','digest','missing','missing',0,'Planned',1,'2026-12-12T00:00:00Z',0);"));
        Assert.Equal(787,fk.SqliteExtendedErrorCode);
    }

    [Fact]
    public async Task HigherDatabaseVersion_IsRejectedWithoutChangingDatabaseBytes()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root, CancellationToken.None);
        using (var connection = OpenRaw(session.StorePath))
            Execute(connection, "CREATE TABLE SchemaInfo(Version INTEGER NOT NULL); INSERT INTO SchemaInfo VALUES(999); CREATE TABLE FutureData(Value TEXT); INSERT INTO FutureData VALUES('keep');");
        var path = Path.Combine(session.StorePath, "catalog.db");
        var before = await File.ReadAllBytesAsync(path);
        await Assert.ThrowsAsync<NotSupportedException>(() => SqliteBackupCatalog.OpenAsync(session, CancellationToken.None));
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.False(File.Exists(path + "-wal"));
    }

    [Fact]
    public async Task MigrationFromV1_PreservesExistingRows()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "destination");
        Guid jobId;
        using (var session = await BackupStoreSession.OpenForBackupAsync(root, CancellationToken.None))
        {
            // Tạo schema v1 thực sự, không đổi nhãn của v2.
            using var connection = OpenRaw(session.StorePath);
            Execute(connection, CatalogSchema.Version1Sql);
            var source = Guid.NewGuid(); var destination = Guid.NewGuid(); jobId = Guid.NewGuid();
            Execute(connection, $"INSERT INTO Roots VALUES('{source}','source','v','f','NTFS','read'); INSERT INTO Roots VALUES('{destination}','destination','v','d','NTFS','read'); INSERT INTO Jobs VALUES('{jobId}','{Guid.NewGuid()}','{new string('a',64)}','{source}','{destination}',0,'Planned',1,'2026-12-12T00:00:00Z');");
            var operation = Guid.NewGuid(); var location = Guid.NewGuid();
            Execute(connection,$"INSERT INTO Operations VALUES('{operation}','{jobId}','bài.txt','ReuseExisting','ExistingVerified',NULL,'saved.txt','v','f',NULL); INSERT INTO ContentLocations VALUES('{location}','{destination}',3,'{new string('a',64)}','saved.txt','v','target','2026-12-12T00:00:00Z','Committed'); INSERT INTO SourceMappings VALUES('{Guid.NewGuid()}','{jobId}','{source}','bài.txt','f',3,'{new string('a',64)}','{location}','{{}}',NULL,'{operation}'); UPDATE Operations SET State='MappingCommitted';");
        }
        using var reopened = await BackupStoreSession.OpenForBackupAsync(root, CancellationToken.None);
        var catalog = await SqliteBackupCatalog.OpenAsync(reopened, CancellationToken.None);
        var preserved = await catalog.ReadAsync(CancellationToken.None);
        Assert.Equal(jobId, Assert.Single(preserved.Jobs).JobId);
        Assert.Equal("bài.txt",Assert.Single(preserved.Mappings).SourceRelativePath);
        Assert.Equal("saved.txt",Assert.Single(preserved.Locations).DestinationRelativePath);
        Assert.Equal(OperationState.MappingCommitted,Assert.Single(preserved.Operations).State);
        using var raw = OpenRaw(reopened.StorePath);
        Assert.Equal(3L, Scalar(raw, "SELECT Version FROM SchemaInfo;"));
        Assert.Equal(2L, Scalar(raw, "SELECT COUNT(*) FROM Roots;"));
    }

    [Fact]
    public async Task IntentIsCommittedBeforeCallerSideEffect_AndInvalidTransitionIsRejected()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root, CancellationToken.None);
        var catalog = await SqliteBackupCatalog.OpenAsync(session, CancellationToken.None);
        var data = await CreateJob(catalog, root);
        var journal = new SqliteOperationJournal(catalog);
        var operation = Operation(data.Job, "file");
        await journal.RecordPlannedAsync(operation, CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.TransitionAsync(operation.OperationId,
            OperationState.Planned, OperationState.SourceQuarantined, CancellationToken.None));
        await journal.TransitionAsync(operation.OperationId, OperationState.Planned, OperationState.CopyIntent, CancellationToken.None);
        using var raw = OpenRaw(session.StorePath);
        Assert.Equal("CopyIntent", Scalar(raw, "SELECT State FROM Operations;"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(session.StorePath, "staging")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.TransitionAsync(operation.OperationId,
            OperationState.Planned, OperationState.CopyIntent, CancellationToken.None));
        Assert.False(CleanupPolicy.Evaluate(new()).Eligible);
    }

    [Fact]
    public async Task JournalWriteFailure_RollsBackIntentAndPreventsCallerSideEffect()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var catalog = await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None);
        var data = await CreateJob(catalog,root);
        var journal = new SqliteOperationJournal(catalog);
        var operation = Operation(data.Job,"file");
        await journal.RecordPlannedAsync(operation,CancellationToken.None);
        using var raw = OpenRaw(session.StorePath);
        Execute(raw,"CREATE TRIGGER FixtureRejectIntent BEFORE UPDATE ON Operations BEGIN SELECT RAISE(ABORT,'fixture journal failure'); END;");
        var sideEffect = Path.Combine(root,"side-effect.txt");
        await Assert.ThrowsAsync<SqliteException>(async () =>
        {
            await journal.TransitionAsync(operation.OperationId,OperationState.Planned,OperationState.CopyIntent,CancellationToken.None);
            await File.WriteAllTextAsync(sideEffect,"must never execute");
        });
        Assert.False(File.Exists(sideEffect));
        var snapshot = await catalog.ReadAsync(CancellationToken.None);
        Assert.Equal(OperationState.Planned,Assert.Single(snapshot.Operations).State);
        Assert.Equal(OperationState.Planned,Assert.Single(snapshot.Jobs).Status);
        Assert.Equal(0L,Scalar(raw,"SELECT ManifestDurable FROM Jobs;"));
        Assert.Empty(snapshot.CleanupOperations);
    }

    [Theory]
    [InlineData(ActionKind.CopyNew,OperationState.ExistingVerified)]
    [InlineData(ActionKind.ReuseExisting,OperationState.CopyIntent)]
    [InlineData(ActionKind.Blocked,OperationState.CopyIntent)]
    public async Task OperationAction_RejectsWrongExecutionBranch(ActionKind action,OperationState next)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var catalog = await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None);
        var data = await CreateJob(catalog,root);
        var operation = Operation(data.Job,"file") with {Action=action};
        var journal = new SqliteOperationJournal(catalog);
        await journal.RecordPlannedAsync(operation,CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.TransitionAsync(operation.OperationId,OperationState.Planned,next,CancellationToken.None));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnicodeCaseAliases_CannotCreateConflictingLocationsOrMappings(bool sourceCollision)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace,"destination");
        using var session = await BackupStoreSession.OpenForBackupAsync(root,CancellationToken.None);
        var catalog = await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None);
        var data = await CreateJob(catalog,root);
        foreach (var index in new[] {0,1})
        {
            var path = sourceCollision ? (index == 0 ? "Đ.txt" : "đ.txt") : "source" + index;
            var target = sourceCollision ? "target" + index : (index == 0 ? @"Đích\a.txt" : @"đích\a.txt");
            var operation = await ExistingOperation(catalog,data.Job,path);
            var location = Location(data.Destination.RootId,target);
            var mapping = Mapping(data.Job,path) with {LocationId=location.LocationId};
            if (index == 0) await catalog.CommitMappingAsync(location,mapping,operation.OperationId,CancellationToken.None);
            else await Assert.ThrowsAsync<SqliteException>(() => catalog.CommitMappingAsync(location,mapping,operation.OperationId,CancellationToken.None));
        }
        Assert.Single((await catalog.ReadAsync(CancellationToken.None)).Mappings);
    }

    internal static async Task<(CatalogRoot Source, CatalogRoot Destination, CatalogJob Job)> CreateJob(SqliteBackupCatalog catalog, string root)
    {
        var source = new CatalogRoot(Guid.NewGuid(), "source-fixture", new("source-volume", "source-file"), "NTFS", "Read");
        var destination = new CatalogRoot(Guid.NewGuid(), root, new("dest-volume", "dest-file"), "NTFS", "ReadWrite");
        var job = new CatalogJob(Guid.NewGuid(), Guid.NewGuid(), new string('a',64), source.RootId, destination.RootId, BackupMode.Backup, OperationState.Planned, true, DateTimeOffset.UtcNow);
        await catalog.CreateJobAsync(source, destination, job, CancellationToken.None);
        return (source, destination, job);
    }
    internal static ContentKey Key => new(3, new string('a',64));
    internal static ContentLocation Location(Guid rootId, string path) => new(Guid.NewGuid(), rootId, Key, path, new("v", Guid.NewGuid().ToString()), DateTimeOffset.UtcNow, LocationState.Committed);
    internal static SourceMapping Mapping(CatalogJob job, string path) => new(Guid.NewGuid(), job.JobId, job.SourceRootId, path, "file-id", Key, Guid.Empty, "{}", null);
    internal static JournalOperation Operation(CatalogJob job, string path) => new(Guid.NewGuid(), job.JobId, path, ActionKind.CopyNew, OperationState.Planned, @".smartbackup\staging\unique.tmp", path, new("v", "f"), null);
    internal static async Task<JournalOperation> ExistingOperation(SqliteBackupCatalog catalog, CatalogJob job, string path)
    {
        var operation = Operation(job, path) with { Action = ActionKind.ReuseExisting };
        var journal = new SqliteOperationJournal(catalog);
        await journal.RecordPlannedAsync(operation, CancellationToken.None);
        await journal.TransitionAsync(operation.OperationId, OperationState.Planned, OperationState.ExistingVerified, CancellationToken.None);
        return operation;
    }
    internal static SqliteConnection OpenRaw(string store)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(store, "catalog.db"), Pooling = false }.ToString());
        connection.Open(); connection.CreateCollation("WINDOWS_PATH",StringComparer.OrdinalIgnoreCase.Compare); return connection;
    }
    internal static object Scalar(SqliteConnection connection, string sql) { using var command = connection.CreateCommand(); command.CommandText = sql; return command.ExecuteScalar()!; }
    internal static void Execute(SqliteConnection connection, string sql) { using var command = connection.CreateCommand(); command.CommandText = sql; command.ExecuteNonQuery(); }
}
