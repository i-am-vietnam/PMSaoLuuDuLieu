using System.Globalization;
using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Planning;

public static class ConflictPolicy
{
    public static VersionDecision Evaluate(SourceMapping? baseline,ContentKey? current,VerificationState destination,bool verifiedCandidate) =>
        (baseline,current,destination) switch
        {
            (null,not null,_) => verifiedCandidate ? VersionDecision.ReuseExisting : VersionDecision.CopyNew,
            (not null,null,VerificationState.BytesEqual) => VersionDecision.KeepHistory,
            (not null,not null,VerificationState.Mismatch) => VersionDecision.Conflict,
            (not null,not null,VerificationState.BytesEqual) => current==baseline.ContentKey ? VersionDecision.Unchanged : VersionDecision.CreateVersion,
            _ => VersionDecision.Blocked
        };
    public static string CreateVersionPath(string relativePath, ContentKey content, DateTimeOffset createdUtc, Guid actionId, int attempt = 0)
    {
        var path = NormalizeRelativePath(relativePath);
        ArgumentOutOfRangeException.ThrowIfNegative(attempt);
        var separator = path.LastIndexOf('\\');
        var directory = path[..(separator + 1)];
        var name = path[(separator + 1)..];
        var dot = name.LastIndexOf('.');
        var extension = dot > 0 ? name[dot..] : "";
        var stem = dot > 0 ? name[..dot] : name;
        var timestamp = createdUtc.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        var retry = attempt == 0 ? "" : "_" + attempt.ToString(CultureInfo.InvariantCulture);
        var suffix = $".__v_{timestamp}_{content.Sha256Hex[..8]}_{actionId.ToString("N")[..6]}{retry}";
        var available = 255 - suffix.Length - extension.Length;
        if (available < 1)
            throw new ArgumentException("Phần mở rộng quá dài để giữ tên phiên bản hợp lệ.", nameof(relativePath));
        var stemLength = Math.Min(stem.Length, available);
        // Không cắt giữa cặp surrogate của ký tự Unicode.
        if (stemLength < stem.Length && char.IsHighSurrogate(stem[stemLength - 1]))
            stemLength--;
        return directory + stem[..stemLength] + suffix + extension;
    }

    public static string NormalizeRelativePath(string relativePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);
        var path = relativePath.Replace('/', '\\');
        var parts = path.Split('\\');
        foreach (var part in parts)
        {
            if (part.Length == 0 || part is "." or ".." || part.EndsWith(' ') || part.EndsWith('.') ||
                part.Any(c => c < 32 || "<>:\"|?*".Contains(c)))
                throw new ArgumentException("Đường dẫn tương đối không hợp lệ.", nameof(relativePath));
            var basename = part.Split('.')[0];
            if (basename.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
                basename.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
                basename.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
                basename.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
                basename.Equals("CONIN$", StringComparison.OrdinalIgnoreCase) ||
                basename.Equals("CONOUT$", StringComparison.OrdinalIgnoreCase) ||
                basename.Equals("CLOCK$", StringComparison.OrdinalIgnoreCase) ||
                (basename.Length == 4 && (basename.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                    basename.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && (basename[3] is >= '1' and <= '9' or '¹' or '²' or '³')))
                throw new ArgumentException("Tên thiết bị không được dùng làm đường dẫn dữ liệu.", nameof(relativePath));
        }
        return path;
    }
}
