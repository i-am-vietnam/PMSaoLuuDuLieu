namespace SmartBackupMove.IntegrationTests;

public class TemporaryWorkspaceTests
{
    [Fact]
    public void Workspace_CreatesMarkerAndDisposesOnlyItsOwnDirectory()
    {
        var workspace = new TemporaryWorkspace();
        var root = workspace.RootPath;
        Assert.True(Directory.Exists(root));
        Assert.True(File.Exists(workspace.MarkerPath));
        Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), root, StringComparison.OrdinalIgnoreCase);
        try
        {
            File.WriteAllText(Path.Combine(root, "tự sinh.txt"), "Chỉ dữ liệu thử nghiệm");
        }
        finally { workspace.Dispose(); }
        Assert.False(Directory.Exists(root));
        workspace.Dispose();
    }

    [Fact]
    public void WrongMarker_RefusesCleanupAndKeepsFixtureData()
    {
        var workspace = new TemporaryWorkspace();
        Assert.True(Directory.Exists(workspace.RootPath));
        var marker = File.ReadAllText(workspace.MarkerPath);
        var path = Path.Combine(workspace.RootPath, "giữ lại.txt");
        File.WriteAllText(path, "Giữ nguyên khi marker không khớp");
        try
        {
            File.WriteAllText(workspace.MarkerPath, "không phải chủ sở hữu");
            Assert.Throws<InvalidOperationException>(() => workspace.Dispose());
            Assert.Equal("Giữ nguyên khi marker không khớp", File.ReadAllText(path));
        }
        finally
        {
            File.WriteAllText(workspace.MarkerPath, marker);
            workspace.Dispose();
        }
    }
}
