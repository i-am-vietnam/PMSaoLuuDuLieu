using SmartBackupMove.Infrastructure.FileSystem;

namespace SmartBackupMove.Infrastructure.Windows;

internal sealed class CloudPlaceholderException(string path, FileAttributes attributes)
    : IOException($"{path}: placeholder cloud/offline, chưa được sao lưu; không mở hoặc hydrate.")
{
    internal string EntryPath { get; } = path;
    internal FileAttributes Attributes { get; } = attributes;

    internal static void Check(string path, FileAttributes attributes)
    {
        if (EntryClassifier.Classify(attributes) == EntryKind.CloudPlaceholder)
            throw new CloudPlaceholderException(path, attributes);
    }
}
