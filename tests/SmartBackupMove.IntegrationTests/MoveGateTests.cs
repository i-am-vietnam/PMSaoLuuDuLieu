using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.Cleanup;
namespace SmartBackupMove.IntegrationTests;
public sealed class MoveGateTests
{
    [Fact]
    public async Task UnverifiedProductGate_RejectsBeforeOpeningOrCreatingAnything()
    {
        using var workspace=new TemporaryWorkspace();var before=BackupStoreTests.Capture(workspace.RootPath);
        var request=new CleanupRequest(Path.Combine(workspace.RootPath,"nonexistent"),Guid.NewGuid(),Guid.NewGuid(),new string('a',64),Path.Combine(workspace.RootPath,"quarantine"),BackupMode.Move,true,true,DateTimeOffset.UtcNow);
        var error=await Assert.ThrowsAsync<InvalidOperationException>(()=>new SourceQuarantineService().VerifyAsync(request,CancellationToken.None));
        Assert.Contains("hai volume",error.Message);Assert.Equal(before,BackupStoreTests.Capture(workspace.RootPath));
    }
}
