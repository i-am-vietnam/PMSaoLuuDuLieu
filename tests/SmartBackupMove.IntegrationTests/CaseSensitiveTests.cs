using SmartBackupMove.Infrastructure.FileSystem;

namespace SmartBackupMove.IntegrationTests;

public class CaseSensitiveTests
{
    [CaseSensitiveFact]
    public async Task CaseSensitiveRoot_IsRejected()
    {
        using var workspace = new TemporaryWorkspace();
        var source = WindowsFixture.CreateRoot(workspace, "source");
        var destination = WindowsFixture.CreateRoot(workspace, "destination");
        var result = WindowsFixture.Run("fsutil.exe", "file", "setCaseSensitiveInfo", source, "enable");
        Assert.Equal(0, result.ExitCode);
        try
        {
            var guard = await new WindowsPathGuard().ValidateAsync(source, destination, CancellationToken.None);
            Assert.False(guard.IsValid);
            Assert.Contains(guard.Errors, e => e.Contains("hoa thường", StringComparison.Ordinal));
            var scan = await new FileScanner().ScanAsync(source, CancellationToken.None);
            Assert.False(scan.IsComplete);
            Assert.Contains(scan.Errors, e => e.Contains("hoa thường", StringComparison.Ordinal));
        }
        finally
        {
            var reset = WindowsFixture.Run("fsutil.exe", "file", "setCaseSensitiveInfo", source, "disable");
            Assert.Equal(0, reset.ExitCode);
        }
    }
}

public sealed class CaseSensitiveFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> Failure = new(() =>
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "case-sensitive");
        var result = WindowsFixture.Run("fsutil.exe", "file", "setCaseSensitiveInfo", root, "enable");
        if (result.ExitCode != 0)
            return "Môi trường không cho bật case-sensitive trên fixture: " + result.Text.Trim();
        var reset = WindowsFixture.Run("fsutil.exe", "file", "setCaseSensitiveInfo", root, "disable");
        if (reset.ExitCode != 0)
            throw new IOException("Không khôi phục được case-sensitive của fixture: " + reset.Text);
        return null;
    });

    public CaseSensitiveFactAttribute() => Skip = Failure.Value;
}
