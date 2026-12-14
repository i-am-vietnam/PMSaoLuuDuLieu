using System.Text;

namespace SmartBackupMove.Performance;

public sealed class PerformanceFixture : IDisposable
{
    private readonly string token = Guid.NewGuid().ToString("N");
    private readonly string tempBoundary = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
    private bool disposed;
    public string Root { get; }
    public string Source => Path.Combine(Root, "source");
    public string Destination => Path.Combine(Root, "destination");
    private string Marker => Path.Combine(Root, ".smartbackup-performance-fixture");

    private PerformanceFixture()
    {
        Root = Path.GetFullPath(Path.Combine(tempBoundary, "SmartBackupMove.Performance", token));
        if (Directory.Exists(Root)) throw new InvalidOperationException("Fixture đã tồn tại; từ chối nhận quyền sở hữu.");
        Directory.CreateDirectory(Root);
        using (var marker = new FileStream(Marker, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(marker)) writer.Write(token);
        Directory.CreateDirectory(Source);
        Directory.CreateDirectory(Destination);
    }

    public static bool CanIncludeLargeFile(long freeBytes, int smallFiles, long largeBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(smallFiles);
        ArgumentOutOfRangeException.ThrowIfNegative(largeBytes);
        return freeBytes >= checked(3L * (smallFiles * 4096L + largeBytes) + 1024L * 1024 * 1024);
    }

    public static PerformanceFixture Create() => new();

    public async Task GenerateAsync(int smallFiles, int distinctContents, long largeBytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentOutOfRangeException.ThrowIfLessThan(smallFiles, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(distinctContents, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(distinctContents, smallFiles);
        ArgumentOutOfRangeException.ThrowIfNegative(largeBytes);
        var drive = new DriveInfo(Path.GetPathRoot(Root)!);
        if (!CanIncludeLargeFile(drive.AvailableFreeSpace, smallFiles, largeBytes))
            throw new IOException("Không đủ dự trữ dung lượng cho nguồn, backup và restore của fixture.");
        for (var index = 0; index < smallFiles; index++)
        {
            ct.ThrowIfCancellationRequested();
            var directory = Path.Combine(Source, (index / 1000).ToString("D4", System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, index.ToString("D6", System.Globalization.CultureInfo.InvariantCulture) + ".bin");
            var bytes = Encoding.ASCII.GetBytes(FormattableString.Invariant($"content-{index % distinctContents:D10}").PadRight(4096, '.'));
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);
            await file.WriteAsync(bytes, ct);
        }
        if (largeBytes == 0) return;
        var buffer = new byte[1024 * 1024];
        Array.Fill(buffer, (byte)17);
        await using var large = new FileStream(Path.Combine(Source, "large.bin"), FileMode.CreateNew, FileAccess.Write, FileShare.None,
            buffer.Length, FileOptions.Asynchronous | FileOptions.SequentialScan);
        for (long remaining = largeBytes; remaining > 0;)
        {
            ct.ThrowIfCancellationRequested();
            var count = (int)Math.Min(remaining, buffer.Length);
            await large.WriteAsync(buffer.AsMemory(0, count), ct);
            remaining -= count;
        }
        await large.FlushAsync(ct);
    }

    public void Dispose()
    {
        if (disposed) return;
        var resolved = Path.GetFullPath(Root);
        if (!resolved.StartsWith(tempBoundary, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(resolved) != token ||
            resolved != Path.Combine(tempBoundary, "SmartBackupMove.Performance", token) ||
            (File.GetAttributes(resolved) & FileAttributes.ReparsePoint) != 0 ||
            !File.Exists(Marker) || (File.GetAttributes(Marker) & FileAttributes.ReparsePoint) != 0 || File.ReadAllText(Marker) != token)
            throw new InvalidOperationException("Không đúng ranh giới hoặc marker fixture; từ chối dọn.");
        var directories = new Stack<string>();
        directories.Push(resolved);
        while (directories.TryPop(out var directory))
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("Fixture có reparse point; từ chối dọn đệ quy.");
                if ((attributes & FileAttributes.Directory) != 0) directories.Push(entry);
            }
        }
        // Ngoại lệ P0: chỉ dọn cây tạm chính fixture này tạo, sau khi xác nhận marker và không có reparse point.
        Directory.Delete(resolved, recursive: true);
        disposed = true;
    }
}
