using System.Security.Cryptography;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Backup;
using SmartBackupMove.Infrastructure.Persistence;
using SmartBackupMove.Infrastructure.Storage;

namespace SmartBackupMove.IntegrationTests;

public class UnexpectedBackupExceptionTests
{
    [Theory]
    [InlineData("capacity",OperationState.Failed)]
    [InlineData("staging",OperationState.NeedsRecovery)]
    [InlineData("disposed-staging",OperationState.NeedsRecovery)]
    [InlineData("rename",OperationState.NeedsRecovery)]
    [InlineData("progress",OperationState.NeedsRecovery)]
    public async Task UnexpectedException_RecordsOperationAndJobBeforeReturning(string point,OperationState expected)
    {
        using var workspace=new TemporaryWorkspace();
        var (source,destination,plan)=await SafeCopyTests.Fixture(workspace);
        var before=SafeCopyTests.Hash(Path.Combine(source,"file.txt"));
        var result=await new BackupExecutor(new UnexpectedIO(destination,point)).ExecuteAsync(plan,
            point=="progress" ? new ThrowingProgress() : null,CancellationToken.None);
        Assert.False(result.IsComplete);
        Assert.False(result.ManifestDurable);
        Assert.Contains("fixture unexpected",result.Error);
        var file=Assert.Single(result.Files);
        Assert.Equal(expected,file.State);
        Assert.Contains("fixture unexpected",file.Error);
        Assert.Equal(before,SafeCopyTests.Hash(Path.Combine(source,"file.txt")));
        await using var session=await BackupStoreSession.OpenForBackupAsync(destination,CancellationToken.None);
        var snapshot=await (await SqliteBackupCatalog.OpenAsync(session,CancellationToken.None)).ReadAsync(CancellationToken.None);
        Assert.Equal(expected,Assert.Single(snapshot.Jobs).Status);
        Assert.Equal(expected,Assert.Single(snapshot.Operations).State);
        Assert.False(snapshot.Jobs[0].ManifestDurable);
        Assert.Equal(point=="progress" ? 1 : 0,snapshot.Mappings.Length);
    }

    private sealed class UnexpectedIO(string root,string point) : BackupFileIO
    {
        private int capacityCalls;
        public override DestinationCapacity GetCapacity(string path)
        {
            if(point=="capacity" && ++capacityCalls==3 && Directory.Exists(Path.Combine(root,".smartbackup"))) throw new CryptographicException("fixture unexpected capacity");
            return base.GetCapacity(path);
        }
        public override FileStream CreateStaging(string path)
        {
            if(point=="staging") {base.CreateStaging(path).Dispose(); throw new CryptographicException("fixture unexpected staging");}
            if(point=="disposed-staging") {base.CreateStaging(path).Dispose(); throw new ObjectDisposedException("fixture unexpected staging");}
            return base.CreateStaging(path);
        }
        public override void MoveNoReplace(string source,string destination)
        {
            base.MoveNoReplace(source,destination);
            if(point=="rename") throw new CryptographicException("fixture unexpected rename");
        }
    }
    private sealed class ThrowingProgress : IProgress<JobProgress>
    {
        public void Report(JobProgress value)
        {
            if(value.FilesCompleted>0) throw new ObjectDisposedException("fixture unexpected progress");
        }
    }
}
