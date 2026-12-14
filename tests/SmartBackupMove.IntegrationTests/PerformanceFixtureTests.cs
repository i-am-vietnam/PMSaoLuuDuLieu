using SmartBackupMove.Performance;

namespace SmartBackupMove.IntegrationTests;

public class PerformanceFixtureTests
{
    [Fact]
    public async Task Generator_ProducesRequestedCountAndDeterministicDuplicateDistribution()
    {
        using var fixture = PerformanceFixture.Create();
        await fixture.GenerateAsync(12, 3, 0, CancellationToken.None);
        var files = Directory.GetFiles(fixture.Source, "*", SearchOption.AllDirectories);
        Assert.Equal(12, files.Length);
        Assert.Equal(3, files.Select(File.ReadAllText).Distinct().Count());
        Assert.All(files.GroupBy(File.ReadAllText), group => Assert.Equal(4, group.Count()));
    }

    [Fact]
    public void Cleanup_RefusesMissingOrChangedMarkerAndPreservesFixture()
    {
        var fixture = PerformanceFixture.Create();
        var marker = Path.Combine(fixture.Root, ".smartbackup-performance-fixture");
        var original = File.ReadAllText(marker);
        File.Delete(marker);
        Assert.Throws<InvalidOperationException>(fixture.Dispose);
        Assert.True(Directory.Exists(fixture.Root));
        File.WriteAllText(marker, "foreign");
        Assert.Throws<InvalidOperationException>(fixture.Dispose);
        File.WriteAllText(marker, original);
        fixture.Dispose();
        Assert.False(Directory.Exists(fixture.Root));
    }

    [Fact]
    public async Task CancelledGenerator_DoesNotCreateSourceFiles()
    {
        using var fixture = PerformanceFixture.Create();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.GenerateAsync(10, 2, 0, cts.Token));
        Assert.Empty(Directory.GetFiles(fixture.Source, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Generator_WritesRequestedLargeLengthAndDeterministicBytes()
    {
        using var fixture = PerformanceFixture.Create();
        await fixture.GenerateAsync(2, 1, 8193, CancellationToken.None);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(fixture.Source, "large.bin"));
        Assert.Equal(8193, bytes.Length);
        Assert.Equal((byte)17, bytes[0]);
        Assert.Equal((byte)17, bytes[^1]);
        Assert.Equal(3, Directory.GetFiles(fixture.Source, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void CapacityDecision_ReservesSourceBackupRestoreAndSafetyMargin()
    {
        const long large = 4L * 1024 * 1024 * 1024;
        var required = 3L * (large + 100_000L * 4096) + 1024L * 1024 * 1024;
        Assert.False(PerformanceFixture.CanIncludeLargeFile(required - 1, 100_000, large));
        Assert.True(PerformanceFixture.CanIncludeLargeFile(required, 100_000, large));
    }

    [JunctionFact]
    public void Cleanup_RefusesJunctionAndPreservesOutsideBoundary()
    {
        using var outside = new TemporaryWorkspace();
        File.WriteAllText(Path.Combine(outside.RootPath, "keep.txt"), "keep");
        var fixture = PerformanceFixture.Create();
        var link = Path.Combine(fixture.Root, "foreign-link");
        try
        {
            WindowsFixture.CreateJunction(link, outside.RootPath);
            Assert.Throws<InvalidOperationException>(fixture.Dispose);
            Assert.Equal("keep", File.ReadAllText(Path.Combine(outside.RootPath, "keep.txt")));
        }
        finally
        {
            if (new DirectoryInfo(link).LinkTarget is not null) Directory.Delete(link);
            fixture.Dispose();
        }
    }
}
