namespace SmartBackupMove.Infrastructure.FileSystem;

internal enum EntryKind { File, Directory, ReparsePoint, CloudPlaceholder }

internal static class EntryClassifier
{
    internal static EntryKind Classify(FileAttributes attributes)
    {
        if (((uint)attributes & (0x1000 | 0x40000 | 0x400000)) != 0)
            return EntryKind.CloudPlaceholder;
        if ((attributes & FileAttributes.ReparsePoint) != 0)
            return EntryKind.ReparsePoint;
        return (attributes & FileAttributes.Directory) != 0 ? EntryKind.Directory : EntryKind.File;
    }
}
