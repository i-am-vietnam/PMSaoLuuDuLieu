using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using SmartBackupMove.Core.Abstractions;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.FileSystem;

namespace SmartBackupMove.IntegrationTests;

public class FileScannerTests
{
    [Fact]
    public async Task UnicodeFile_PreservesNameHashAndIdentity()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "nguồn");
        var name = "Bài tập tiếng Việt.txt";
        await File.WriteAllTextAsync(Path.Combine(root, name), "abc", new UTF8Encoding(false));
        var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
        Assert.True(scan.IsComplete, string.Join("; ", scan.Errors));
        var file = Assert.Single(scan.Files);
        Assert.Equal(name, file.RelativePath);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", file.ContentKey?.Sha256Hex);
        Assert.Equal(3, file.Length);
        Assert.NotEmpty(file.FileId);
        Assert.NotEmpty(file.VolumeId);
        Assert.Equal(scan.RootIdentity.VolumeId, file.VolumeId);
        Assert.NotEqual(Guid.Empty, file.RootId);
    }

    [JunctionFact]
    public async Task Junction_IsNotFollowed()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var other = WindowsFixture.CreateRoot(workspace, "other");
        await File.WriteAllTextAsync(Path.Combine(other, "not-scanned.txt"), "outside");
        var junction = Path.Combine(root, "junction");
        WindowsFixture.CreateJunction(junction, other);
        try
        {
            var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
            Assert.Empty(scan.Files);
            Assert.Contains(scan.Exclusions, e => e.Contains(junction, StringComparison.Ordinal));
        }
        finally { WindowsFixture.RemoveJunction(workspace, junction); }
    }

    [JunctionFact]
    public async Task AncestorReplacement_CannotRedirectScanOutsideSelectedRoot()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, @"container\source");
        var alternateRoot = WindowsFixture.CreateRoot(workspace, @"alternate\source");
        foreach (var name in new[] { "a.txt", "b.txt" })
        {
            await File.WriteAllTextAsync(Path.Combine(root, name), "inside");
            await File.WriteAllTextAsync(Path.Combine(alternateRoot, name), "outside sentinel");
        }
        var parent = Path.Combine(workspace.RootPath, "container");
        var movedParent = Path.Combine(workspace.RootPath, "moved");
        var moved = false;
        var blocked = false;
        var attempted = false;
        var hasher = new CallbackHasher(() =>
        {
            attempted = true;
            try { Directory.Move(parent, movedParent); moved = true; }
            catch (IOException) { blocked = true; return; }
            WindowsFixture.CreateJunction(parent, Path.Combine(workspace.RootPath, "alternate"));
        });
        try
        {
            var scan = await new FileScanner(hasher).ScanAsync(root, CancellationToken.None);
            Assert.True(attempted);
            Assert.True(blocked || !scan.IsComplete, "Đổi cha phải bị chặn hoặc scan thiếu, không đọc qua alias.");
            var sentinel = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("outside sentinel")));
            Assert.DoesNotContain(scan.Files, f => f.ContentKey?.Sha256Hex == sentinel);
        }
        finally
        {
            if (new DirectoryInfo(parent).LinkTarget is not null)
                WindowsFixture.RemoveJunction(workspace, parent);
            if (moved)
                Directory.Move(movedParent, parent);
        }
    }

    [Fact]
    public async Task UnreadableBranch_MakesScanIncomplete()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var denied = WindowsFixture.CreateRoot(workspace, @"source\denied");
        await File.WriteAllTextAsync(Path.Combine(denied, "secret.txt"), "fixture");
        var directory = new DirectoryInfo(denied);
        var original = directory.GetAccessControl();
        var restricted = directory.GetAccessControl();
        restricted.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null),
            FileSystemRights.ListDirectory, AccessControlType.Deny));
        try
        {
            directory.SetAccessControl(restricted);
            var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
            Assert.False(scan.IsComplete);
            Assert.Contains(scan.Errors, e => e.Contains(denied, StringComparison.Ordinal));
        }
        finally
        {
            var restore = new DirectorySecurity();
            restore.SetSecurityDescriptorBinaryForm(original.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
            directory.SetAccessControl(restore);
        }
    }

    [Fact]
    public async Task HardLink_IsMarkedNotSupportedForMove()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var original = Path.Combine(root, "original.txt");
        await File.WriteAllTextAsync(original, "abc");
        Assert.True(WindowsFixture.CreateHardLink(Path.Combine(root, "linked.txt"), original, IntPtr.Zero),
            $"CreateHardLink Win32={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}");
        var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
        Assert.Equal(2, scan.Files.Length);
        Assert.All(scan.Files, f =>
        {
            Assert.False(f.SupportedForMove);
            Assert.Contains(f.MoveBlockReasons, r => r.Contains("hard link", StringComparison.OrdinalIgnoreCase));
        });
        Assert.Equal(scan.Files[0].FileId, scan.Files[1].FileId);
    }

    [Fact]
    public async Task AlternateDataStream_IsMarkedNotSupportedForMove()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var path = Path.Combine(root, "file.txt");
        await File.WriteAllTextAsync(path, "abc");
        await File.WriteAllTextAsync(path + ":extra", "ADS fixture");
        var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
        var file = Assert.Single(scan.Files);
        Assert.False(file.SupportedForMove);
        Assert.Contains(file.MoveBlockReasons, r => r.Contains("ADS", StringComparison.Ordinal));
        Assert.NotNull(file.ContentKey);
    }

    [Fact]
    public async Task OfflineFile_IsNeverOpenedForHash()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var path = Path.Combine(root, "offline.bin");
        await File.WriteAllTextAsync(path, "fixture");
        var attributes = File.GetAttributes(path);
        File.SetAttributes(path, attributes | FileAttributes.Offline);
        try
        {
            var scan = await new FileScanner(new RejectReadHasher()).ScanAsync(root, CancellationToken.None);
            Assert.Empty(scan.Files);
            var file = Assert.Single(scan.CloudExclusions);
            Assert.False(file.SupportedForMove);
            Assert.NotEmpty(scan.Exclusions);
            Assert.False(scan.IsComplete);
        }
        finally { File.SetAttributes(path, attributes); }
    }

    [Fact]
    public async Task OfflineDirectory_IsNotTraversed()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var offline = WindowsFixture.CreateRoot(workspace, @"source\offline");
        await File.WriteAllTextAsync(Path.Combine(offline, "not-read.txt"), "fixture");
        var attributes = File.GetAttributes(offline);
        File.SetAttributes(offline, attributes | FileAttributes.Offline);
        try
        {
            var scan = await new FileScanner(new RejectReadHasher()).ScanAsync(root, CancellationToken.None);
            Assert.Empty(scan.Files);
            Assert.False(scan.IsComplete);
            Assert.Contains(scan.Exclusions, e => e.Contains(offline, StringComparison.Ordinal));
        }
        finally { File.SetAttributes(offline, attributes); }
    }

    [Fact]
    public async Task LockedFile_ReportsClearError()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var path = Path.Combine(root, "locked.txt");
        await File.WriteAllTextAsync(path, "fixture");
        await using var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
        Assert.False(scan.IsComplete);
        Assert.Contains(scan.Errors, e => e.Contains(path, StringComparison.Ordinal) && e.Contains("32", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ScanCancellation_PropagatesAndNeverReturnsCompleteResult()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        await File.WriteAllTextAsync(Path.Combine(root, "a"), "fixture");
        using var cancellation = new CancellationTokenSource();
        var scanner = new FileScanner(new CancellingHasher(cancellation));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scanner.ScanAsync(root, cancellation.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SmartBackupDirectory_RequiresValidOwnerMarker(bool valid)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var internalRoot = WindowsFixture.CreateRoot(workspace, @"source\.smartbackup");
        await File.WriteAllTextAsync(Path.Combine(internalRoot, "user-data.txt"), "fixture");
        if (valid)
            await File.WriteAllTextAsync(Path.Combine(internalRoot, "owner.json"), JsonSerializer.Serialize(new
            {
                StoreId = Guid.NewGuid(), SchemaVersion = 1,
                CreatedUtc = new DateTimeOffset(2026, 12, 12, 0, 0, 0, TimeSpan.Zero), MachineName = "TEST"
            }));
        var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
        if (valid)
        {
            Assert.Empty(scan.Files);
            Assert.Contains(scan.Exclusions, e => e.Contains(internalRoot, StringComparison.Ordinal));
        }
        else
        {
            Assert.Contains(scan.Files, f => f.RelativePath == @".smartbackup\user-data.txt");
            Assert.Contains(scan.Warnings, w => w.Contains("owner.json", StringComparison.Ordinal));
        }
    }

    [Theory]
    [InlineData("{\"SchemaVersion\":\"1\",\"StoreId\":\"11111111-1111-1111-1111-111111111111\"}")]
    [InlineData("not json")]
    public async Task InvalidOwnerMarker_IsScannedAsUserData(string marker)
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var internalRoot = WindowsFixture.CreateRoot(workspace, @"source\.smartbackup");
        await File.WriteAllTextAsync(Path.Combine(internalRoot, "owner.json"), marker);
        var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
        Assert.True(scan.IsComplete, string.Join("; ", scan.Errors));
        Assert.Contains(scan.Files, f => f.RelativePath == @".smartbackup\owner.json");
        Assert.NotEmpty(scan.Warnings);
    }

    [Fact]
    public async Task LockedOwnerMarker_DoesNotHideReadableUserFiles()
    {
        using var workspace = new TemporaryWorkspace();
        var root = WindowsFixture.CreateRoot(workspace, "source");
        var management = WindowsFixture.CreateRoot(workspace, @"source\.smartbackup");
        var marker = Path.Combine(management, "owner.json");
        await File.WriteAllTextAsync(marker, "fixture marker");
        await File.WriteAllTextAsync(Path.Combine(management, "user-data.txt"), "fixture user data");
        await using var locked = new FileStream(marker, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var scan = await new FileScanner().ScanAsync(root, CancellationToken.None);
        Assert.False(scan.IsComplete);
        Assert.Contains(scan.Errors, e => e.Contains(marker, StringComparison.Ordinal));
        Assert.Contains(scan.Files, f => f.RelativePath == @".smartbackup\user-data.txt");
    }

    [Fact]
    public async Task DryRunScan_DoesNotChangeTrees()
    {
        using var workspace = new TemporaryWorkspace();
        var source = WindowsFixture.CreateRoot(workspace, "nguồn");
        var destination = WindowsFixture.CreateRoot(workspace, "đích");
        var nested = WindowsFixture.CreateRoot(workspace, @"nguồn\Đã học");
        await File.WriteAllTextAsync(Path.Combine(nested, "Bài tập.txt"), "abc");
        await File.WriteAllTextAsync(Path.Combine(destination, "different-name.txt"), "abc");
        var before = SnapshotTrees(source, destination);
        var scanner = new FileScanner();
        var progress = new InlineProgress();
        var guard = await new WindowsPathGuard().ValidateAsync(source, destination, CancellationToken.None);
        Assert.True(guard.IsValid, string.Join("; ", guard.Errors));
        Assert.True((await scanner.ScanAsync(source, CancellationToken.None, progress)).IsComplete);
        Assert.True((await scanner.ScanAsync(destination, CancellationToken.None, progress)).IsComplete);
        Assert.Equal(before, SnapshotTrees(source, destination));
        Assert.NotEmpty(progress.Values);
        Assert.Contains(progress.Values, p => p.FilesCompleted > 0 && p.BytesRead > 0);
    }

    private static string[] SnapshotTrees(params string[] roots) => roots.SelectMany(root =>
        Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Select(path =>
            Directory.Exists(path) ? "DIR:" + path : $"FILE:{path}:{new FileInfo(path).Length}:{HashFile(path)}"))
        .Order(StringComparer.Ordinal).ToArray();

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private sealed class RejectReadHasher : IContentHasher
    {
        public Task<ContentKey> ComputeAsync(Stream stream, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Placeholder/offline không được mở để hash.");
    }

    private sealed class CancellingHasher(CancellationTokenSource cancellation) : IContentHasher
    {
        public Task<ContentKey> ComputeAsync(Stream stream, CancellationToken cancellationToken)
        {
            cancellation.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
            throw new InvalidOperationException("Cancellation phải lan truyền.");
        }
    }

    private sealed class CallbackHasher(Action action) : IContentHasher
    {
        private bool called;
        public Task<ContentKey> ComputeAsync(Stream stream, CancellationToken cancellationToken)
        {
            if (!called) { called = true; action(); }
            return new Sha256ContentHasher().ComputeAsync(stream, cancellationToken);
        }
    }

    private sealed class InlineProgress : IProgress<JobProgress>
    {
        internal List<JobProgress> Values { get; } = [];
        public void Report(JobProgress value) => Values.Add(value);
    }
}
