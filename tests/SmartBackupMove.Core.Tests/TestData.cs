using System.Collections.Immutable;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

internal static class TestData
{
    internal static readonly DateTimeOffset Time = new(2026, 12, 12, 8, 30, 0, TimeSpan.Zero);
    internal static readonly Guid PlanId = Guid.Parse("7f921e00-0000-0000-0000-000000000001");
    internal static readonly BackupRequest Request = new(@"D:\ThuMucUSB2", @"G:\Kho", BackupMode.Backup, []);
    internal static ContentKey Key(char digit = 'a') => new(100, new string(digit, 64));
    internal static FileSnapshot File(string path, char digit = 'a') =>
        new(Guid.Parse("00000000-0000-0000-0000-000000000001"), path, "volume", path,
            100, Time, FileAttributes.Normal, Key(digit), true);
    internal static ScanResult Scan(params FileSnapshot[] files) => new([.. files], [], [], true, new("volume", "root"));
    internal static BackupPlan Build(ScanResult source, ScanResult? destination = null)
    {
        destination ??= Scan();
        // Bằng chứng mô phỏng của fixture Core; không dùng cho dữ liệu thật.
        var comparisons = source.Files.SelectMany(s => destination.Files.Where(d => d.ContentKey == s.ContentKey)
            .Select(d => new ByteComparison(s, d, false, VerificationState.BytesEqual)))
            .Concat(source.Files.SelectMany(s => source.Files.Where(p => string.CompareOrdinal(p.RelativePath, s.RelativePath) < 0 && p.ContentKey == s.ContentKey)
                .Select(p => new ByteComparison(s, p, true, VerificationState.BytesEqual)))).ToImmutableArray();
        return new BackupPlanner(Time, PlanId).Build(Request, source, destination, new(comparisons, 0, 0));
    }
}
