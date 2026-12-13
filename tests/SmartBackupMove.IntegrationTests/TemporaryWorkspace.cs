namespace SmartBackupMove.IntegrationTests;

internal sealed class TemporaryWorkspace : IDisposable
{
    private readonly string token = Guid.NewGuid().ToString("N");
    private readonly string tempRoot = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    private bool disposed;
    public string RootPath { get; }
    public string MarkerPath => Path.Combine(RootPath, ".smartbackup-test-owner");

    public TemporaryWorkspace()
    {
        RootPath = Path.GetFullPath(Path.Combine(tempRoot, "SmartBackupMove.Tests", token));
        if (Directory.Exists(RootPath))
            throw new InvalidOperationException("Thư mục test đã tồn tại; từ chối nhận làm chủ.");
        Directory.CreateDirectory(RootPath);
        using var stream = new FileStream(MarkerPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var writer = new StreamWriter(stream);
        writer.Write(token);
    }

    public void Dispose()
    {
        if (disposed)
            return;
        var resolved = Path.GetFullPath(RootPath);
        if (!resolved.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(resolved) != token ||
            (File.GetAttributes(resolved) & FileAttributes.ReparsePoint) != 0 ||
            !File.Exists(MarkerPath) ||
            (File.GetAttributes(MarkerPath) & FileAttributes.ReparsePoint) != 0 ||
            File.ReadAllText(MarkerPath) != token)
            throw new InvalidOperationException("Không đúng thư mục tạm hoặc marker sở hữu; từ chối dọn.");
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        if (Directory.EnumerateFileSystemEntries(resolved, "*", options)
            .Any(path => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0))
            throw new InvalidOperationException("Fixture có reparse point; từ chối dọn đệ quy.");
        // Ngoại lệ duy nhất theo P0: đúng fixture tự tạo và marker đã xác nhận.
        Directory.Delete(resolved, recursive: true);
        disposed = true;
    }
}
