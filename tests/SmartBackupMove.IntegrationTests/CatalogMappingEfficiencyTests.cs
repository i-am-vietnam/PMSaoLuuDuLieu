using Microsoft.Data.Sqlite;
using SmartBackupMove.Infrastructure.Persistence;

namespace SmartBackupMove.IntegrationTests;

public class CatalogMappingEfficiencyTests
{
    [Fact]
    public void PreviousMapping_SeeksWindowsPathWithinEachJobInsteadOfGrowingSourceRootPrefix()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + SqliteBackupCatalog.PreviousMappingSql;
        command.Parameters.AddWithValue("$root", "source");
        command.Parameters.AddWithValue("$path", "Folder/File.txt");
        using var reader = command.ExecuteReader();
        var details = new List<string>();
        while (reader.Read()) details.Add(reader.GetString(3));
        Assert.Contains(details, detail => detail.Contains("UX_SourceMappings_WindowsPath", StringComparison.Ordinal) &&
            detail.Contains("JobId=? AND SourceRelativePath=?", StringComparison.Ordinal));
        Assert.DoesNotContain(details, detail => detail.Contains("TEMP B-TREE", StringComparison.Ordinal));
    }

    [Fact]
    public void PreviousMapping_UsesLatestDurableVerifiedJobForSameRootAndWindowsPath()
    {
        using var connection = Open();
        AddJobMapping(connection, "old", "z-old-mapping", "source", "Folder/tiếng.txt", true, "BackupVerified");
        AddJobMapping(connection, "winner", "a-new-mapping", "source", "FOLDER/TIẾNG.TXT", true, "BackupVerified");
        AddJobMapping(connection, "other-root", "wrong-root", "other-source", "Folder/tiếng.txt", true, "BackupVerified");
        AddJobMapping(connection, "other-path", "wrong-path", "source", "Folder/tiếng.txt.other", true, "BackupVerified");
        AddJobMapping(connection, "partial", "not-durable", "source", "Folder/tiếng.txt", false, "BackupVerified");
        AddJobMapping(connection, "failed", "not-verified", "source", "Folder/tiếng.txt", true, "Failed");
        Assert.Equal("a-new-mapping", Previous(connection, "source", "folder/tiếng.txt"));
        Assert.Equal("wrong-root", Previous(connection, "other-source", "folder/tiếng.txt"));
        Assert.Null(Previous(connection, "missing-root", "folder/tiếng.txt"));
        Assert.Null(Previous(connection, "source", "absent.txt"));
    }

    [Fact]
    public void MappingCompletion_SeeksBothStateRangesInsteadOfScanningCommittedPrefix()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + SqliteBackupCatalog.UpdateJobMappingStatusSql;
        command.Parameters.AddWithValue("$job", "job");
        using var reader = command.ExecuteReader();
        var details = new List<string>();
        while (reader.Read()) details.Add(reader.GetString(3));
        Assert.Contains(details, detail => detail.Contains("IX_Operations_JobState", StringComparison.Ordinal) && detail.Contains("State<?", StringComparison.Ordinal));
        Assert.Contains(details, detail => detail.Contains("IX_Operations_JobState", StringComparison.Ordinal) && detail.Contains("State>?", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Planned")]
    [InlineData("ExistingVerified")]
    [InlineData("FileCommitted")]
    [InlineData("MappingCommitted")]
    [InlineData("BackupVerified")]
    [InlineData("Failed")]
    [InlineData("Cancelled")]
    [InlineData("NeedsRecovery")]
    [InlineData("")]
    [InlineData("A_future_state")]
    [InlineData("Z_future_state")]
    [InlineData("mappingcommitted")]
    [InlineData("未来状態")]
    public void MappingCompletion_PreservesNotEqualSemanticsForEveryStateIncludingFutureStrings(string state)
    {
        using var connection = Open();
        AddOperation(connection, "committed", "job", "MappingCommitted");
        AddOperation(connection, "tested", "job", state);
        AddOperation(connection, "unrelated", "other", "Planned");
        ExecuteCompletion(connection);
        using var read = connection.CreateCommand();
        read.CommandText = "SELECT Status FROM Jobs WHERE JobId='job'";
        Assert.Equal(state == "MappingCommitted" ? "MappingCommitted" : "Planned", read.ExecuteScalar());
    }

    [Fact]
    public void MappingCompletion_EmptyJobCompletesRegardlessOfUnrelatedPendingOperations()
    {
        using var connection = Open();
        AddOperation(connection, "unrelated", "other", "Planned");
        ExecuteCompletion(connection);
        using var read = connection.CreateCommand();
        read.CommandText = "SELECT Status FROM Jobs WHERE JobId='job'";
        Assert.Equal("MappingCommitted", read.ExecuteScalar());
    }

    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        connection.CreateCollation("WINDOWS_PATH", StringComparer.OrdinalIgnoreCase.Compare);
        using var command = connection.CreateCommand();
        command.CommandText = CatalogSchema.Version1Sql + CatalogSchema.Version2Sql + CatalogSchema.Version3Sql + CatalogSchema.Version4Sql + """
            INSERT INTO Roots VALUES('source','source','v','s','NTFS','Read');
            INSERT INTO Roots VALUES('other-source','other-source','v','other-s','NTFS','Read');
            INSERT INTO Roots VALUES('destination','destination','v','d','NTFS','ReadWrite');
            INSERT INTO Jobs(JobId,PlanId,PlanDigest,SourceRootId,DestinationRootId,Mode,Status,ScanComplete,CreatedUtc)
            VALUES('job','plan','digest','source','destination',0,'Planned',1,'2026-12-14T00:00:00Z'),
                  ('other','plan2','digest','source','destination',0,'Planned',1,'2026-12-14T00:00:00Z');
            """;
        command.ExecuteNonQuery();
        return connection;
    }

    private static void AddJobMapping(SqliteConnection connection, string job, string mapping, string root, string path, bool durable, string status)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO Jobs(JobId,PlanId,PlanDigest,SourceRootId,DestinationRootId,Mode,Status,ScanComplete,CreatedUtc,ManifestDurable)
            VALUES($job,$job,'digest',$root,'destination',0,$status,1,'2026-12-14T00:00:00Z',$durable);
            INSERT INTO Operations(OperationId,JobId,SourceRelativePath,Action,State,ExpectedVolumeId,ExpectedFileId)
            VALUES($mapping,$job,$path,'CopyNew','ExistingVerified','v','f');
            INSERT INTO ContentLocations(LocationId,DestinationRootId,Length,Sha256,DestinationRelativePath,VolumeId,FileId,VerifiedUtc,State)
            VALUES($mapping,'destination',0,$hash,$mapping,'v',$mapping,'2026-12-14T00:00:00Z','Committed');
            INSERT INTO SourceMappings VALUES($mapping,$job,$root,$path,'f',0,$hash,$mapping,'metadata',NULL,$mapping);
            """;
        command.Parameters.AddWithValue("$job", job);
        command.Parameters.AddWithValue("$mapping", mapping);
        command.Parameters.AddWithValue("$root", root);
        command.Parameters.AddWithValue("$path", path);
        command.Parameters.AddWithValue("$status", status);
        command.Parameters.AddWithValue("$durable", durable ? 1 : 0);
        command.Parameters.AddWithValue("$hash", new string('a', 64));
        command.ExecuteNonQuery();
    }

    private static string? Previous(SqliteConnection connection, string root, string path)
    {
        using var command = connection.CreateCommand();
        command.CommandText = SqliteBackupCatalog.PreviousMappingSql;
        command.Parameters.AddWithValue("$root", root);
        command.Parameters.AddWithValue("$path", path);
        return command.ExecuteScalar() as string;
    }

    private static void AddOperation(SqliteConnection connection, string id, string job, string state)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Operations(OperationId,JobId,SourceRelativePath,Action,State,ExpectedVolumeId,ExpectedFileId) VALUES($id,$job,$id,'CopyNew',$state,'v','f');";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$job", job);
        command.Parameters.AddWithValue("$state", state);
        command.ExecuteNonQuery();
    }

    private static void ExecuteCompletion(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SqliteBackupCatalog.UpdateJobMappingStatusSql;
        command.Parameters.AddWithValue("$job", "job");
        Assert.Equal(1, command.ExecuteNonQuery());
        transaction.Commit();
    }
}
