using SmartBackupMove.Infrastructure.Windows;

namespace SmartBackupMove.IntegrationTests;

public class DirectoryReadLeaseTests
{
    [Fact]
    public void DirectoryLease_BlocksAncestorReplacementUntilDisposed()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, @"container\source");
        var container = Path.Combine(workspace.RootPath, "container");
        var renamed = Path.Combine(workspace.RootPath, "renamed");
        try
        {
            using (DirectoryReadLease.Acquire(root, CancellationToken.None))
                Assert.Throws<IOException>(() => Directory.Move(container, renamed));
            Directory.Move(container, renamed);
            Assert.True(Directory.Exists(Path.Combine(renamed, "source")));
        }
        finally
        {
            if (Directory.Exists(renamed))
                Directory.Move(renamed, container);
        }
    }
}
