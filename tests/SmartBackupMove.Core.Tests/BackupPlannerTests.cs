using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

public class BackupPlannerTests
{
    [Fact]
    public void SameContentDifferentFolders_ReusesExisting()
    {
        var plan = TestData.Build(TestData.Scan(TestData.File(@"Đã học\BaiTap.pdf")),
            TestData.Scan(TestData.File(@"Ổ D\MucRon\Đã học\BaiTap.pdf")));
        var action = Assert.Single(plan.Actions);
        Assert.Equal(ActionKind.ReuseExisting, action.Kind);
        Assert.Equal(@"Ổ D\MucRon\Đã học\BaiTap.pdf", action.TargetRelativePath);
        Assert.Null(action.DependsOnActionId);
    }

    [Fact]
    public void SamePathDifferentContent_KeepsBoth()
    {
        var plan = TestData.Build(TestData.Scan(TestData.File("BaiTap.pdf")),
            TestData.Scan(TestData.File("BaiTap.pdf", 'b')));
        var action = Assert.Single(plan.Actions);
        Assert.Equal(ActionKind.KeepBothVersion, action.Kind);
        Assert.NotEqual("BaiTap.pdf", action.TargetRelativePath);
        Assert.EndsWith(".pdf", action.TargetRelativePath);
    }

    [Fact]
    public void SameSizeAndTimeDifferentHash_IsNotDuplicate()
    {
        var plan = TestData.Build(TestData.Scan(TestData.File("a.txt")), TestData.Scan(TestData.File("b.txt", 'b')));
        Assert.Equal(ActionKind.CopyNew, Assert.Single(plan.Actions).Kind);
    }

    [Fact]
    public void TwoNewSourcesSameContent_HaveOnePrimary()
    {
        var plan = TestData.Build(TestData.Scan(TestData.File("b.txt"), TestData.File("a.txt")));
        var primary = Assert.Single(plan.Actions, a => a.Kind == ActionKind.CopyNew);
        var dependent = Assert.Single(plan.Actions, a => a.Kind == ActionKind.ReusePlanned);
        Assert.Equal("a.txt", primary.Source.RelativePath);
        Assert.Equal(primary.ActionId, dependent.DependsOnActionId);
        Assert.Equal(primary.TargetRelativePath, dependent.TargetRelativePath);
        Assert.NotEqual(primary.ActionId, dependent.ActionId);
    }

    [Fact]
    public void EverySourceFile_HasExactlyOneAction()
    {
        var source = TestData.Scan(TestData.File("a"), TestData.File("b"), TestData.File("c", 'c'));
        var plan = TestData.Build(source);
        Assert.Equal(3, plan.Actions.Length);
        foreach (var file in source.Files)
            Assert.Single(plan.Actions, a => a.Source == file);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void IncompleteScan_BlocksPlan(bool sourceComplete, bool destinationComplete)
    {
        var plan = TestData.Build(TestData.Scan(TestData.File("a")) with { IsComplete = sourceComplete },
            TestData.Scan() with { IsComplete = destinationComplete });
        Assert.False(plan.ScanComplete);
        Assert.False(plan.IsExecutable);
        Assert.Equal(ActionKind.Blocked, Assert.Single(plan.Actions).Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnsafeDestinationPath_ReturnsBlockedPlanForEverySource(bool isComplete)
    {
        var source = TestData.Scan(TestData.File("a"), TestData.File("b", 'b'));
        var destination = TestData.Scan(TestData.File(@"..\outside.txt")) with { IsComplete = isComplete };
        var plan = TestData.Build(source, destination);
        Assert.False(plan.IsExecutable);
        Assert.False(plan.ScanComplete);
        Assert.Equal(2, plan.Actions.Length);
        Assert.All(plan.Actions, action =>
        {
            Assert.Equal(ActionKind.Blocked, action.Kind);
            Assert.Null(action.TargetRelativePath);
            Assert.NotEmpty(action.Reason);
        });
        foreach (var file in source.Files)
            Assert.Single(plan.Actions, action => action.Source == file);
    }

    [Fact]
    public void Plan_IsDeterministic()
    {
        var source = TestData.Scan(TestData.File("c", 'c'), TestData.File("a"), TestData.File("b"));
        var first = TestData.Build(source);
        var second = TestData.Build(source);
        var reordered = TestData.Build(source with { Files = [.. source.Files.Reverse()] });
        Assert.Matches("^[a-f0-9]{64}$", first.PlanDigest);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first.Actions), System.Text.Json.JsonSerializer.Serialize(second.Actions));
        Assert.Equal(first.PlanDigest, second.PlanDigest);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(first.Actions), System.Text.Json.JsonSerializer.Serialize(reordered.Actions));
        Assert.Equal(first.PlanDigest, reordered.PlanDigest);
        Assert.Equal(new[] { "a", "b", "c" }, first.Actions.Select(a => a.Source.RelativePath));
    }

    [Fact]
    public void ChangingRequest_ChangesDigest()
    {
        var planner = new BackupPlanner(TestData.Time, TestData.PlanId);
        var scan = TestData.Scan(TestData.File("a"));
        var original = planner.Build(TestData.Request, scan, TestData.Scan());
        foreach (var request in new[] {
            TestData.Request with { SourceRoot = @"E:\Khác" },
            TestData.Request with { DestinationRoot = @"H:\Khác" },
            TestData.Request with { Mode = BackupMode.Move },
            TestData.Request with { Filters = ["*.pdf"] } })
            Assert.NotEqual(original.PlanDigest, planner.Build(request, scan, TestData.Scan()).PlanDigest);
    }

    [Fact]
    public void MissingContentKey_BlocksThatSource()
    {
        var plan = TestData.Build(TestData.Scan(TestData.File("a") with { ContentKey = null }));
        Assert.Equal(ActionKind.Blocked, Assert.Single(plan.Actions).Kind);
        Assert.False(plan.IsExecutable);
    }

    [Fact]
    public void VersionTargetAlreadyOccupied_UsesAnotherName()
    {
        var source = TestData.Scan(TestData.File("a.pdf"));
        var destination = TestData.Scan(TestData.File("a.pdf", 'b'));
        var initial = Assert.Single(TestData.Build(source, destination).Actions);
        Assert.NotNull(initial.TargetRelativePath);
        var occupied = destination with { Files = [.. destination.Files, TestData.File(initial.TargetRelativePath, 'c')] };
        var actual = Assert.Single(TestData.Build(source, occupied).Actions);
        Assert.Equal(ActionKind.KeepBothVersion, actual.Kind);
        Assert.NotEqual(initial.TargetRelativePath, actual.TargetRelativePath);
        Assert.DoesNotContain(occupied.Files, f => string.Equals(f.RelativePath, actual.TargetRelativePath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DuplicateDestinationCandidates_ChoosesOrdinalPath()
    {
        var plan = TestData.Build(TestData.Scan(TestData.File("source")),
            TestData.Scan(TestData.File("z"), TestData.File("a")));
        Assert.Equal("a", Assert.Single(plan.Actions).TargetRelativePath);
    }

    [Fact]
    public void InconsistentLength_BlocksSource()
    {
        var plan = TestData.Build(TestData.Scan(TestData.File("a") with { Length = 200 }));
        Assert.Equal(ActionKind.Blocked, Assert.Single(plan.Actions).Kind);
    }

    [Fact]
    public void FileBlocksParentDirectory_PlanIsBlocked()
    {
        var plan = TestData.Build(TestData.Scan(TestData.File(@"folder\a.txt")), TestData.Scan(TestData.File("folder", 'b')));
        Assert.Equal(ActionKind.Blocked, Assert.Single(plan.Actions).Kind);
        Assert.False(plan.IsExecutable);
    }
}
