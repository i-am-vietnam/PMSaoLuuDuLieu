using Microsoft.Win32.SafeHandles;

namespace SmartBackupMove.Infrastructure.Windows;

internal sealed class DirectoryReadLease : IDisposable
{
    private readonly List<SafeFileHandle> handles = [];
    internal SafeFileHandle RootHandle => handles[^1];
    internal bool ContainsIdentity(SmartBackupMove.Core.Models.FileIdentity identity) =>
        handles.Any(handle => NativeMethods.GetInfo(handle, "thư mục báo cáo").Identity == identity);

    internal static DirectoryReadLease Acquire(string path, CancellationToken cancellationToken)
    {
        var lease = new DirectoryReadLease();
        try
        {
            var ancestors = new Stack<string>();
            for (string? current = path; current is not null; current = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(current)))
                ancestors.Push(current);
            // Mở từ volume xuống leaf; cha luôn bị giữ trước khi xử lý thành phần tiếp theo.
            foreach (var current in ancestors)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CloudPlaceholderException.Check(current, File.GetAttributes(current));
                var handle = NativeMethods.OpenMetadata(current, stable: true);
                lease.handles.Add(handle);
                var info = NativeMethods.GetInfo(handle, current);
                CloudPlaceholderException.Check(current, (FileAttributes)info.Attributes);
                if (((FileAttributes)info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
                    throw new IOException($"{current}: root hoặc thư mục cha là reparse point/không phải thư mục.");
                NativeMethods.RejectCaseSensitive(handle, current);
            }
            return lease;
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        for (var i = handles.Count - 1; i >= 0; i--)
            handles[i].Dispose();
        handles.Clear();
    }
}
