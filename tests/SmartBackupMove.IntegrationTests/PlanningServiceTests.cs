using System.Text;
using SmartBackupMove.Core.Abstractions;
using SmartBackupMove.Core.Models;
using SmartBackupMove.Infrastructure.FileSystem;
using SmartBackupMove.Infrastructure.Planning;

namespace SmartBackupMove.IntegrationTests;

public class PlanningServiceTests
{
    [Fact]
    public async Task BaiTapDifferentTrees_ReusesBytesVerifiedExistingFile()
    {
        using var workspace = new TemporaryWorkspace();
        var source = WindowsFixture.CreateRoot(workspace, "ThuMucUSB2");
        var destination = WindowsFixture.CreateRoot(workspace, "Ổ D");
        await Write(source, @"Đã học\BaiTap.pdf", "abc");
        await Write(destination, @"MucRon\Đã học\BaiTap.pdf", "abc");
        var result = await new PlanningService().BuildAsync(Request(source, destination), CancellationToken.None);
        var action = Assert.Single(result.Plan.Actions);
        Assert.Equal(ActionKind.ReuseExisting, action.Kind);
        Assert.Equal(@"MucRon\Đã học\BaiTap.pdf", action.TargetRelativePath);
        Assert.Equal(VerificationState.BytesEqual, action.Verification);
        Assert.Equal(0, result.Plan.Summary.NewContentBytes);
        Assert.Equal(3, result.Plan.Summary.ExistingContentBytes);
        Assert.Equal(6, result.Plan.Summary.BytesReadForVerification);
    }

    [Fact]
    public async Task DifferentNameAndExtension_ReusesExisting()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "a.pdf", "abc"); await Write(b, "other.dat", "abc");
        var result = await new PlanningService().BuildAsync(Request(a, b), CancellationToken.None);
        Assert.Equal("other.dat", Assert.Single(result.Plan.Actions).TargetRelativePath);
    }

    [Fact]
    public async Task DuplicateDestinations_ChoosesOrdinalAndReportsUncomparedCandidatesSeparately()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "source", "abc"); await Write(b, "z", "abc"); await Write(b, "a", "abc");
        var result = await new PlanningService().BuildAsync(Request(a, b), CancellationToken.None);
        Assert.Equal("a", Assert.Single(result.Plan.Actions).TargetRelativePath);
        Assert.Equal(0, result.Plan.Summary.ExistingDuplicateCopies);
        Assert.Equal(1,result.Plan.Summary.PossibleDuplicateCopies);
        Assert.Equal("z",Assert.Single(result.Plan.PossibleDuplicatePaths));
    }

    [Fact]
    public async Task DestinationLengthsNotInSource_AreNotHashed()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "source", "abc"); await Write(b, "match", "abc"); await Write(b, "large", "1234567890");
        var hasher = new LengthRecordingHasher();
        var result = await new PlanningService(hasher).BuildAsync(Request(a, b), CancellationToken.None);
        Assert.DoesNotContain(10L, hasher.Lengths);
        Assert.Null(Assert.Single(result.DestinationScan.Files, f => f.RelativePath == "large").ContentKey);
        Assert.True(result.Plan.ScanComplete);
    }

    [Fact]
    public async Task HashEqualButBytesDifferent_IsNotReused()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "a", "abc"); await Write(b, "a", "xyz");
        var result = await new PlanningService(new ConstantHasher()).BuildAsync(Request(a, b), CancellationToken.None);
        var action = Assert.Single(result.Plan.Actions);
        Assert.Equal(ActionKind.KeepBothVersion, action.Kind);
        Assert.Equal(VerificationState.Mismatch, action.Verification);
    }

    [Fact]
    public async Task MismatchCandidate_TriesNextCandidate()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "source", "abc"); await Write(b, "a-bad", "xyz"); await Write(b, "z-good", "abc");
        var result = await new PlanningService(new ConstantHasher()).BuildAsync(Request(a, b), CancellationToken.None);
        Assert.Equal("z-good", Assert.Single(result.Plan.Actions).TargetRelativePath);
        Assert.Equal(VerificationState.BytesEqual, result.Plan.Actions[0].Verification);
    }

    [Fact]
    public async Task TwoNewSourcesSameBytes_HaveOneVerifiedPrimary()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "a", "abc"); await Write(a, "b", "abc");
        var result = await new PlanningService().BuildAsync(Request(a, b), CancellationToken.None);
        var primary = Assert.Single(result.Plan.Actions, x => x.Kind == ActionKind.CopyNew);
        var dependent = Assert.Single(result.Plan.Actions, x => x.Kind == ActionKind.ReusePlanned);
        Assert.Equal(primary.ActionId, dependent.DependsOnActionId);
        Assert.Equal(VerificationState.BytesEqual, dependent.Verification);
        Assert.Equal(3, result.Plan.Summary.NewContentBytes);
    }

    [Fact]
    public async Task HashCollisionBetweenSources_DoesNotSharePrimary()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "a", "abc"); await Write(a, "b", "xyz");
        var result = await new PlanningService(new ConstantHasher()).BuildAsync(Request(a, b), CancellationToken.None);
        Assert.Equal(2, result.Plan.Actions.Count(x => x.Kind == ActionKind.CopyNew));
    }

    [Fact]
    public async Task MissingCandidate_DoesNotAuthorizeCleanup()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "source", "abc"); await Write(b, "target", "abc");
        var scanner = new FileScanner();
        var source = await scanner.ScanAsync(a, CancellationToken.None);
        var destination = await scanner.ScanAsync(b, CancellationToken.None);
        File.Delete(Path.Combine(b, "target")); // Chỉ file fixture tự tạo, có marker ở workspace.
        var result = await new PlanningService().BuildFromScansAsync(Request(a, b), source, destination, CancellationToken.None);
        var action = Assert.Single(result.Plan.Actions);
        Assert.NotEqual(ActionKind.ReuseExisting, action.Kind);
        Assert.Equal(VerificationState.Missing, action.Verification);
        Assert.False(SmartBackupMove.Core.Planning.CleanupPolicy.Evaluate(new()).Eligible);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StagingFile_IsNeverReuseTarget(bool managed)
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        if(managed)
        {
            await using var session=await SmartBackupMove.Infrastructure.Storage.BackupStoreSession.OpenForBackupAsync(b,CancellationToken.None);
        }
        await Write(a, "source", "abc"); await Write(b, @".smartbackup\staging\unfinished.tmp", "abc");
        var result = await new PlanningService().BuildAsync(Request(a, b), CancellationToken.None);
        Assert.Equal(managed ? ActionKind.CopyNew : ActionKind.Blocked, Assert.Single(result.Plan.Actions).Kind);
    }

    [Fact]
    public async Task IncompleteScan_BlocksExecution()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "source", "abc");
        var scanner = new FileScanner();
        var source = await scanner.ScanAsync(a, CancellationToken.None);
        var destination = await scanner.ScanAsync(b, CancellationToken.None);
        var result = await new PlanningService().BuildFromScansAsync(Request(a, b), source with { IsComplete = false }, destination, CancellationToken.None);
        Assert.False(result.Plan.IsExecutable);
        Assert.Equal(ActionKind.Blocked, Assert.Single(result.Plan.Actions).Kind);
    }

    [Fact]
    public async Task ExistingEmptyDirectory_KeepsBothWithVersionedFileName()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "occupied", "abc");
        Directory.CreateDirectory(Path.Combine(b, "occupied"));
        var result = await new PlanningService().BuildAsync(Request(a, b), CancellationToken.None);
        Assert.Equal(ActionKind.KeepBothVersion, Assert.Single(result.Plan.Actions).Kind);
        Assert.NotEqual("occupied", result.Plan.Actions[0].TargetRelativePath);
    }

    [Fact]
    public async Task ScannerToPlanner_DryRunLeavesBothTreesUnchanged()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, @"Đã học\Bài.pdf", "abc"); await Write(a, "mới.txt", "new");
        await Write(a, "mới khác.txt", "new"); await Write(b, @"nhánh khác\saved.dat", "abc");
        var before = Capture(a, b);
        var result = await new PlanningService().BuildAsync(Request(a, b), CancellationToken.None);
        Assert.Equal(before, Capture(a, b));
        Assert.False(Directory.Exists(Path.Combine(a,".smartbackup")));
        Assert.False(Directory.Exists(Path.Combine(b,".smartbackup")));
        Assert.Equal(3, result.Plan.Actions.Length);
        Assert.Single(result.Plan.Actions, x => x.Kind == ActionKind.ReuseExisting);
        Assert.Single(result.Plan.Actions, x => x.Kind == ActionKind.CopyNew);
        Assert.Single(result.Plan.Actions, x => x.Kind == ActionKind.ReusePlanned);
    }

    [Fact]
    public async Task IncludeFilter_LimitsActionsAndDestinationHashLengths()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, "a.pdf", "abc"); await Write(a, "b.txt", "12345"); await Write(b, "not-needed", "12345");
        var result = await new PlanningService().BuildAsync(Request(a, b) with { Filters = ["*.pdf"] }, CancellationToken.None);
        Assert.Equal("a.pdf", Assert.Single(result.Plan.Actions).Source.RelativePath);
        Assert.Null(Assert.Single(result.DestinationScan.Files).ContentKey);
    }

    [Fact]
    public async Task CloudRoot_RemainsVisibleEvenWhenOtherRootCannotBeScanned()
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var attributes = File.GetAttributes(a);
        File.SetAttributes(a, attributes | FileAttributes.Offline);
        try
        {
            var result = await new PlanningService().BuildAsync(Request(a, Path.Combine(workspace.RootPath, "missing")), CancellationToken.None);
            Assert.False(result.Plan.ScanComplete);
            Assert.Single(result.SourceScan.CloudExclusions);
            Assert.False(result.SourceScan.CloudExclusions[0].SupportedForMove);
        }
        finally { File.SetAttributes(a, attributes); }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ParentBecomesOfflineAfterScan_DoesNotReadBytes(bool sourceParent, bool rootChanged)
    {
        using var workspace = new TemporaryWorkspace();
        var a = WindowsFixture.CreateRoot(workspace, "source");
        var b = WindowsFixture.CreateRoot(workspace, "destination");
        await Write(a, @"branch\file", "abc"); await Write(b, @"branch\file", "abc");
        var scanner = new FileScanner();
        var source = await scanner.ScanAsync(a, CancellationToken.None);
        var destination = await scanner.ScanAsync(b, CancellationToken.None);
        var parent = rootChanged ? (sourceParent ? a : b) : Path.Combine(sourceParent ? a : b, "branch");
        var attributes = File.GetAttributes(parent);
        File.SetAttributes(parent, attributes | FileAttributes.Offline);
        try
        {
            var result = await new PlanningService().BuildFromScansAsync(Request(a, b), source, destination, CancellationToken.None);
            Assert.Equal(0, result.Plan.Summary.BytesReadForVerification);
            var scan = sourceParent ? result.SourceScan : result.DestinationScan;
            Assert.False(scan.IsComplete);
            Assert.Equal(rootChanged ? "." : "branch", Assert.Single(scan.CloudExclusions).RelativePath);
            Assert.False(result.Plan.IsExecutable);
        }
        finally { File.SetAttributes(parent, attributes); }
    }

    private static string[] Capture(params string[] roots) => roots.SelectMany(root =>
        Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories).Select(path =>
        {
            if (Directory.Exists(path)) return "DIR:" + path;
            using var stream = File.OpenRead(path);
            return $"{path}:{stream.Length}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream))}";
        })).Order(StringComparer.Ordinal).ToArray();

    private static BackupRequest Request(string a, string b) => new(a, b, BackupMode.Backup, []);
    internal static async Task Write(string root, string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false));
    }

    private sealed class ConstantHasher : IContentHasher
    {
        public Task<ContentKey> ComputeAsync(Stream stream, CancellationToken cancellationToken) => Task.FromResult(new ContentKey(stream.Length, new string('a', 64)));
    }
    private sealed class LengthRecordingHasher : IContentHasher
    {
        internal List<long> Lengths { get; } = [];
        public Task<ContentKey> ComputeAsync(Stream stream, CancellationToken cancellationToken)
        {
            Lengths.Add(stream.Length);
            return new Sha256ContentHasher().ComputeAsync(stream, cancellationToken);
        }
    }
}
