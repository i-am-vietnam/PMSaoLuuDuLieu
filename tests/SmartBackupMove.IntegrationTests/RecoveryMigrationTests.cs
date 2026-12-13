using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class RecoveryMigrationTests
{
    [Fact]
    public async Task Version2To3_PreservesExistingMappingsAndLeavesLegacyProofUnavailable()
    {
        using var workspace=new TemporaryWorkspace();
        var destination=WindowsFixture.CreateRoot(workspace,"destination");
        Guid jobId; Guid mappingId;
        await using(var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None))
        {
            using var raw=CatalogRecoveryTests.OpenRaw(session.StorePath);
            CatalogRecoveryTests.Execute(raw,CatalogSchema.Version1Sql+CatalogSchema.Version2Sql);
            var source=Guid.NewGuid(); var target=Guid.NewGuid(); jobId=Guid.NewGuid(); mappingId=Guid.NewGuid();
            var op=Guid.NewGuid(); var location=Guid.NewGuid();
            CatalogRecoveryTests.Execute(raw,$"""
                INSERT INTO Roots VALUES('{source}','source','v','s','NTFS','Read');
                INSERT INTO Roots VALUES('{target}','destination','v','d','NTFS','ReadWrite');
                INSERT INTO Jobs VALUES('{jobId}','{Guid.NewGuid()}','{new string('a',64)}','{source}','{target}',0,'Failed',1,'2026-12-12T00:00:00Z',0);
                INSERT INTO Operations VALUES('{op}','{jobId}','file.txt','CopyNew','FileCommitted','.smartbackup\staging\{op}.tmp','file.txt','v','s',NULL);
                INSERT INTO ContentLocations VALUES('{location}','{target}',3,'{new string('a',64)}','file.txt','v','f','2026-12-12T00:00:00Z','Committed');
                INSERT INTO SourceMappings VALUES('{mappingId}','{jobId}','{source}','file.txt','s',3,'{new string('a',64)}','{location}','fixture-metadata',NULL,'{op}');
                UPDATE Operations SET State='MappingCommitted';
                """);
        }
        await using var reopened=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var catalog=await SqliteBackupCatalog.OpenAsync(reopened,CancellationToken.None);
        var snapshot=await catalog.ReadAsync(CancellationToken.None);
        using var check=CatalogRecoveryTests.OpenRaw(reopened.StorePath);
        Assert.Equal(3L,CatalogRecoveryTests.Scalar(check,"SELECT Version FROM SchemaInfo;"));
        Assert.Equal(jobId,Assert.Single(snapshot.Jobs).JobId);
        Assert.Equal(mappingId,Assert.Single(snapshot.Mappings).MappingId);
        Assert.Null(Assert.Single(snapshot.Operations).ExpectedContentKey);
        Assert.Null(snapshot.Operations[0].StagingIdentity);
        Assert.False(snapshot.Jobs[0].RecoveryResolved);
        Assert.Equal("Pending",snapshot.Operations[0].Resolution);
    }
}

