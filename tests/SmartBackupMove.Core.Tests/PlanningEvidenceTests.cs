using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

public class PlanningEvidenceTests
{
    [Fact]
    public void NoByteEvidence_DoesNotProduceReuseExisting()
    {
        var plan = new BackupPlanner(TestData.Time, TestData.PlanId).Build(TestData.Request,
            TestData.Scan(TestData.File("source")), TestData.Scan(TestData.File("target")));
        Assert.DoesNotContain(plan.Actions, a => a.Kind == ActionKind.ReuseExisting);
    }

    [Fact]
    public void NoSourceByteEvidence_DoesNotProduceReusePlanned()
    {
        var plan = new BackupPlanner(TestData.Time, TestData.PlanId).Build(TestData.Request,
            TestData.Scan(TestData.File("a"), TestData.File("b")), TestData.Scan());
        Assert.Equal(2, plan.Actions.Count(a => a.Kind == ActionKind.CopyNew));
    }

    [Fact]
    public void ChangingRoot_InvalidatesPlan()
    {
        var state = new PlanViewState();
        state.Set(TestData.Build(TestData.Scan(TestData.File("a"))));
        state.RequestChanged(TestData.Request with { DestinationRoot = @"H:\new" });
        Assert.False(state.IsCurrent);
        Assert.NotNull(state.Plan);
    }

    [Fact]
    public void ChangingFilterOrMode_InvalidatesPlan()
    {
        foreach (var request in new[] { TestData.Request with { Filters = ["*.pdf"] }, TestData.Request with { Mode = BackupMode.Move } })
        {
            var state = new PlanViewState();
            state.Set(TestData.Build(TestData.Scan()));
            state.RequestChanged(request);
            Assert.False(state.IsCurrent);
        }
    }
}
