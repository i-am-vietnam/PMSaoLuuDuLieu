namespace SmartBackupMove.Infrastructure.Persistence;

internal static class CatalogSchema
{
    internal const string Version4Sql="""
        ALTER TABLE CleanupOperations ADD COLUMN UndoRelativePath TEXT;
        ALTER TABLE CleanupOperations ADD COLUMN ErrorCode TEXT;
        ALTER TABLE CleanupOperations ADD COLUMN UndoConfirmedUtc TEXT;
        UPDATE SchemaInfo SET Version=4;
        """;
    internal const string Version3Sql="""
        ALTER TABLE Jobs ADD COLUMN RecoveryResolved INTEGER NOT NULL DEFAULT 0 CHECK(RecoveryResolved IN (0,1));
        ALTER TABLE Jobs ADD COLUMN PartialManifestId TEXT;
        UPDATE Jobs SET RecoveryResolved=1 WHERE ManifestDurable=1;
        ALTER TABLE ContentLocations ADD COLUMN RecoveryAcknowledged INTEGER NOT NULL DEFAULT 0 CHECK(RecoveryAcknowledged IN (0,1));
        ALTER TABLE Operations ADD COLUMN ExpectedLength INTEGER;
        ALTER TABLE Operations ADD COLUMN ExpectedSha256 TEXT;
        ALTER TABLE Operations ADD COLUMN SourceMetadata TEXT;
        ALTER TABLE Operations ADD COLUMN StagingVolumeId TEXT;
        ALTER TABLE Operations ADD COLUMN StagingFileId TEXT;
        ALTER TABLE Operations ADD COLUMN PreviousMappingId TEXT REFERENCES SourceMappings(MappingId);
        ALTER TABLE Operations ADD COLUMN Resolution TEXT NOT NULL DEFAULT 'Pending';
        UPDATE SchemaInfo SET Version=3;
        """;
    internal const string Version1Sql = """
        CREATE TABLE SchemaInfo(Version INTEGER NOT NULL CHECK(Version >= 1));
        CREATE UNIQUE INDEX IX_SchemaInfo_SingleRow ON SchemaInfo((1));
        INSERT INTO SchemaInfo VALUES(1);
        CREATE TABLE Roots(RootId TEXT PRIMARY KEY NOT NULL, DisplayPath TEXT NOT NULL, VolumeId TEXT NOT NULL, RootFileId TEXT NOT NULL, FileSystem TEXT NOT NULL, Capabilities TEXT NOT NULL);
        CREATE TABLE Jobs(JobId TEXT PRIMARY KEY NOT NULL, PlanId TEXT NOT NULL, PlanDigest TEXT NOT NULL,
          SourceRootId TEXT NOT NULL REFERENCES Roots(RootId), DestinationRootId TEXT NOT NULL REFERENCES Roots(RootId),
          Mode INTEGER NOT NULL CHECK(Mode IN (0,1)), Status TEXT NOT NULL, ScanComplete INTEGER NOT NULL CHECK(ScanComplete IN (0,1)), CreatedUtc TEXT NOT NULL);
        CREATE TABLE ContentLocations(LocationId TEXT PRIMARY KEY NOT NULL, DestinationRootId TEXT NOT NULL REFERENCES Roots(RootId),
          Length INTEGER NOT NULL CHECK(Length >= 0), Sha256 TEXT NOT NULL CHECK(length(Sha256)=64 AND Sha256 NOT GLOB '*[^0-9a-f]*'),
          DestinationRelativePath TEXT NOT NULL COLLATE NOCASE, VolumeId TEXT NOT NULL, FileId TEXT NOT NULL, VerifiedUtc TEXT NOT NULL,
          State TEXT NOT NULL CHECK(State IN ('Committed','Invalid')), UNIQUE(DestinationRootId,DestinationRelativePath));
        CREATE TABLE Operations(OperationId TEXT PRIMARY KEY NOT NULL, JobId TEXT NOT NULL REFERENCES Jobs(JobId),
          SourceRelativePath TEXT NOT NULL, Action TEXT NOT NULL, State TEXT NOT NULL, StagingRelativePath TEXT, FinalRelativePath TEXT,
          ExpectedVolumeId TEXT NOT NULL, ExpectedFileId TEXT NOT NULL, ErrorCode TEXT);
        CREATE TABLE SourceMappings(MappingId TEXT PRIMARY KEY NOT NULL, JobId TEXT NOT NULL REFERENCES Jobs(JobId),
          SourceRootId TEXT NOT NULL REFERENCES Roots(RootId), SourceRelativePath TEXT NOT NULL COLLATE NOCASE, SourceFileId TEXT NOT NULL,
          Length INTEGER NOT NULL, Sha256 TEXT NOT NULL, LocationId TEXT NOT NULL REFERENCES ContentLocations(LocationId),
          OriginalMetadata TEXT NOT NULL, PreviousMappingId TEXT REFERENCES SourceMappings(MappingId),
          OperationId TEXT NOT NULL UNIQUE REFERENCES Operations(OperationId), UNIQUE(JobId,SourceRelativePath));
        CREATE TABLE CleanupOperations(OperationId TEXT PRIMARY KEY NOT NULL, MappingId TEXT NOT NULL REFERENCES SourceMappings(MappingId),
          OriginalRelativePath TEXT NOT NULL, QuarantinePath TEXT NOT NULL, SourceVolumeId TEXT NOT NULL, SourceFileId TEXT NOT NULL,
          State TEXT NOT NULL, ConfirmedUtc TEXT NOT NULL, VerifiedUtc TEXT);
        CREATE TRIGGER SourceMappings_ValidateInsert BEFORE INSERT ON SourceMappings BEGIN
          SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM ContentLocations l JOIN Jobs j ON j.JobId=NEW.JobId
            JOIN Operations o ON o.OperationId=NEW.OperationId AND o.JobId=j.JobId
            WHERE l.LocationId=NEW.LocationId AND l.State='Committed' AND l.Length=NEW.Length AND l.Sha256=NEW.Sha256
            AND l.DestinationRootId=j.DestinationRootId AND NEW.SourceRootId=j.SourceRootId
            AND o.SourceRelativePath=NEW.SourceRelativePath COLLATE WINDOWS_PATH AND o.State IN ('ExistingVerified','FileCommitted'))
          THEN RAISE(ABORT,'Mapping requires a committed matching location and verified operation') END;
        END;
        CREATE TRIGGER SourceMappings_NoRewrite BEFORE UPDATE ON SourceMappings BEGIN
          SELECT RAISE(ABORT,'Source mappings are immutable; create a version');
        END;
        """;

    internal const string Version2Sql = """
        ALTER TABLE Jobs ADD COLUMN ManifestDurable INTEGER NOT NULL DEFAULT 0 CHECK(ManifestDurable IN (0,1));
        CREATE INDEX IX_ContentLocations_Content ON ContentLocations(Length,Sha256);
        CREATE INDEX IX_ContentLocations_Identity ON ContentLocations(DestinationRootId,VolumeId,FileId);
        CREATE INDEX IX_SourceMappings_Path ON SourceMappings(SourceRootId,SourceRelativePath);
        CREATE INDEX IX_SourceMappings_Identity ON SourceMappings(SourceRootId,SourceFileId);
        CREATE INDEX IX_Operations_JobState ON Operations(JobId,State);
        CREATE INDEX IX_CleanupOperations_Mapping ON CleanupOperations(MappingId);
        CREATE INDEX IX_Roots_Identity ON Roots(VolumeId,RootFileId);
        CREATE UNIQUE INDEX UX_ContentLocations_WindowsPath ON ContentLocations(DestinationRootId,DestinationRelativePath COLLATE WINDOWS_PATH);
        CREATE UNIQUE INDEX UX_SourceMappings_WindowsPath ON SourceMappings(JobId,SourceRelativePath COLLATE WINDOWS_PATH);
        UPDATE SchemaInfo SET Version=2;
        """;
}

internal sealed record DatabaseDiagnostics(long ForeignKeys, long Synchronous, string JournalMode);
internal static class CatalogDiagnostics
{
    internal static Task<DatabaseDiagnostics> ReadAsync(SqliteBackupCatalog catalog, CancellationToken ct) => catalog.Database.RunAsync(() =>
        new DatabaseDiagnostics(Convert.ToInt64(catalog.Database.Scalar("PRAGMA foreign_keys;")),
            Convert.ToInt64(catalog.Database.Scalar("PRAGMA synchronous;")), (string)catalog.Database.Scalar("PRAGMA journal_mode;")!), ct);
}
