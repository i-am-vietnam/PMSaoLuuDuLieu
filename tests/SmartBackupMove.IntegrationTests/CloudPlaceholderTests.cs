using SmartBackupMove.Infrastructure.FileSystem;

namespace SmartBackupMove.IntegrationTests;

public class CloudPlaceholderTests
{
    public static IEnumerable<object[]> PlaceholderAttributes()
    {
        foreach (var flag in new[] { 0x1000, 0x40000, 0x400000 })
            foreach (var directory in new[] { false, true })
                foreach (var reparse in new[] { false, true })
                    yield return [(FileAttributes)flag | (directory ? FileAttributes.Directory : 0) | (reparse ? FileAttributes.ReparsePoint : 0)];
    }

    [Theory]
    [MemberData(nameof(PlaceholderAttributes))]
    public void CloudFlags_TakePriorityOverReparse_ForFilesAndDirectories(FileAttributes attributes)
    {
        Assert.Equal(EntryKind.CloudPlaceholder, EntryClassifier.Classify(attributes));
    }

    [Fact]
    public async Task OfflineEntry_HasSeparateCloudExclusionAndIncompleteScan()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var file = Path.Combine(root, "chưa tải.bin");
        await File.WriteAllTextAsync(file, "fixture");
        var original = File.GetAttributes(file);
        File.SetAttributes(file, original | FileAttributes.Offline);
        try
        {
            var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
            Assert.False(scan.IsComplete);
            var exclusion = Assert.Single(scan.CloudExclusions);
            Assert.Equal("chưa tải.bin", exclusion.RelativePath);
            Assert.False(exclusion.IsDirectory);
            Assert.False(exclusion.SupportedForMove);
            Assert.Contains("chưa được sao lưu", exclusion.Reason);
            Assert.NotEmpty(scan.Exclusions);
            Assert.DoesNotContain(scan.Files, f => f.ContentKey is not null);
        }
        finally { File.SetAttributes(file, original); }
    }
}
