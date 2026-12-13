namespace SmartBackupMove.Core.Models;

public sealed record CloudPlaceholderExclusion(string RelativePath, bool IsDirectory, FileAttributes Attributes, string Reason)
{
    public bool SupportedForMove => false;
}
