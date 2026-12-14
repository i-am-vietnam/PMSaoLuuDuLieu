using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class CleanupMigrationTests
{
    [Fact]
    public async Task Version3To4_PreservesCleanupHistoryAndAddsNullableUndoProof()
    {
        using var workspace=new TemporaryWorkspace();var destination=WindowsFixture.CreateRoot(workspace,"destination");
        var job=Guid.NewGuid();var mapping=Guid.NewGuid();var cleanup=Guid.NewGuid();var source=Guid.NewGuid();var target=Guid.NewGuid();var op=Guid.NewGuid();var location=Guid.NewGuid();
        await using(var store=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None))
        using(var raw=CatalogRecoveryTests.OpenRaw(store.StorePath))
        {
            CatalogRecoveryTests.Execute(raw,CatalogSchema.Version1Sql+CatalogSchema.Version2Sql+CatalogSchema.Version3Sql);
            CatalogRecoveryTests.Execute(raw,$"""
                INSERT INTO Roots VALUES('{source}','source','v','s','NTFS','Read');
                INSERT INTO Roots VALUES('{target}','destination','v2','d','NTFS','ReadWrite');
                INSERT INTO Jobs(JobId,PlanId,PlanDigest,SourceRootId,DestinationRootId,Mode,Status,ScanComplete,CreatedUtc,ManifestDurable,RecoveryResolved)
                VALUES('{job}','{Guid.NewGuid()}','{new string('a',64)}','{source}','{target}',0,'BackupVerified',1,'2026-12-14T00:00:00Z',1,1);
                INSERT INTO Operations(OperationId,JobId,SourceRelativePath,Action,State,ExpectedVolumeId,ExpectedFileId)
                VALUES('{op}','{job}','file.txt','CopyNew','FileCommitted','v','s');
                INSERT INTO ContentLocations(LocationId,DestinationRootId,Length,Sha256,DestinationRelativePath,VolumeId,FileId,VerifiedUtc,State)
                VALUES('{location}','{target}',3,'{new string('a',64)}','file.txt','v2','f','2026-12-14T00:00:00Z','Committed');
                INSERT INTO SourceMappings VALUES('{mapping}','{job}','{source}','file.txt','s',3,'{new string('a',64)}','{location}','fixture',NULL,'{op}');
                UPDATE Operations SET State='MappingCommitted';
                INSERT INTO CleanupOperations VALUES('{cleanup}','{mapping}','file.txt','quarantine','v','s','SourceQuarantined','2026-12-14T00:00:00Z','2026-12-14T00:00:00Z');
                """);
        }
        await using var reopened=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var catalog=await SqliteBackupCatalog.OpenAsync(reopened,CancellationToken.None);var snapshot=await catalog.ReadAsync(CancellationToken.None);
        using var check=CatalogRecoveryTests.OpenRaw(reopened.StorePath);
        Assert.Equal(4L,CatalogRecoveryTests.Scalar(check,"SELECT Version FROM SchemaInfo;"));
        Assert.Equal(mapping,Assert.Single(snapshot.Mappings).MappingId);Assert.Equal(cleanup,Assert.Single(snapshot.CleanupOperations).OperationId);
        Assert.Null(CatalogRecoveryTests.Scalar(check,"SELECT UndoRelativePath FROM CleanupOperations;") is DBNull ? null : CatalogRecoveryTests.Scalar(check,"SELECT UndoRelativePath FROM CleanupOperations;"));
    }
}
