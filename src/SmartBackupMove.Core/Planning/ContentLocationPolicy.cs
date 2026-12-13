namespace SmartBackupMove.Core.Planning;

public static class ContentLocationPolicy
{
    public static bool IsStaging(string relativePath)
    {
        var parts = relativePath.Replace('/', '\\').Split('\\');
        return Enumerable.Range(0, Math.Max(0, parts.Length - 1)).Any(i =>
            parts[i].Equals(".smartbackup", StringComparison.OrdinalIgnoreCase) &&
            parts[i + 1].Equals("staging", StringComparison.OrdinalIgnoreCase));
    }
}
