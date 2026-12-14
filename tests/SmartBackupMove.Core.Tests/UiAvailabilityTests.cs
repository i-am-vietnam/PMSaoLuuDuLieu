using SmartBackupMove.Core.Models;
using SmartBackupMove.Core.Planning;

namespace SmartBackupMove.Core.Tests;

public class UiAvailabilityTests
{
    private static readonly BackupRequest Request = new(@"C:\source", @"D:\destination", BackupMode.Backup, []);
    private static BackupPlan Plan => new(Guid.NewGuid(), new string('a', 64), Request, [], true, DateTimeOffset.UtcNow);
    private static BackupExecutionResult Job => new(Guid.NewGuid(), [], true, true, null);

    [Fact]
    public void Unscanned_OnlyReadOnlyEntryPointsAreAvailable()
    {
        var state = Evaluate();
        Assert.True(state.CanScan);
        Assert.True(state.CanRecover);
        Assert.True(state.CanRestore);
        Assert.False(state.CanBackup || state.CanExport || state.CanCleanup || state.CanCancel);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScanningOrRunning_OnlyCancelIsAvailable(bool hasPlan)
    {
        var state = Evaluate(plan: hasPlan ? Plan : null, current: true, busy: true, job: Job);
        Assert.True(state.CanCancel);
        Assert.False(state.CanScan || state.CanExport || state.CanBackup || state.CanRecover ||
            state.CanRestore || state.CanSelectMove || state.CanCleanup);
    }

    [Fact]
    public void CurrentPlan_UsesExistingBackupAvailability()
    {
        Assert.True(Evaluate(Plan, current: true).CanBackup);
        Assert.True(Evaluate(Plan, current: true).CanExport);
        Assert.False(Evaluate(Plan with { ScanComplete = false }, current: true).CanBackup);
        Assert.False(Evaluate(Plan, current: false).CanBackup);
        Assert.False(Evaluate(Plan, current: false).CanExport);
    }

    [Fact]
    public void PendingRecovery_BlocksBackupAndMoveButAllowsInspection()
    {
        var state = Evaluate(Plan, current: true, recovery: true, job: Job);
        Assert.False(state.CanBackup || state.CanSelectMove || state.CanCleanup);
        Assert.True(state.CanRecover);
        Assert.True(state.CanExport);
    }

    [Fact]
    public void MoveSelectionAfterFullBackup_RequiresMatchingRequestAndVerifiedGate()
    {
        var move = Request with { Mode = BackupMode.Move };
        Assert.True(Evaluate().CanSelectMove);
        Assert.False(Evaluate(verified: false).CanSelectMove);
        Assert.True(Evaluate(Plan, job: Job, request: move).CanCleanup);
        Assert.False(Evaluate(Plan, job: Job).CanCleanup);
        Assert.False(Evaluate(Plan, job: Job, request: move, verified: false).CanCleanup);
        Assert.False(Evaluate(Plan, job: Job, request: move, recovery: true).CanCleanup);
        Assert.False(Evaluate(Plan, job: Job, request: move with { SourceRoot = @"C:\other" }).CanCleanup);
        Assert.False(Evaluate(Plan, job: Job, request: move with { DestinationRoot = @"E:\other" }).CanCleanup);
        Assert.False(Evaluate(Plan, job: Job, request: move with { Filters = ["*.pdf"] }).CanCleanup);
    }

    [Fact]
    public void IncompleteOrNonDurableJobOrIncompletePlan_NeverEnablesCleanup()
    {
        var move = Request with { Mode = BackupMode.Move };
        Assert.False(Evaluate(Plan, request: move).CanCleanup);
        Assert.False(Evaluate(Plan, job: Job with { IsComplete = false }, request: move).CanCleanup);
        Assert.False(Evaluate(Plan, job: Job with { ManifestDurable = false }, request: move).CanCleanup);
        Assert.False(Evaluate(Plan with { ScanComplete = false }, job: Job, request: move).CanCleanup);
    }

    [Fact]
    public void MissingRoots_DisablesScanAndDestinationInspection()
    {
        var state = Evaluate(request: Request with { SourceRoot = "", DestinationRoot = "" });
        Assert.False(state.CanScan || state.CanRecover);
        Assert.True(state.CanRestore);
    }

    private static UiAvailability Evaluate(BackupPlan? plan = null, bool current = false,
        bool busy = false, bool recovery = false, BackupExecutionResult? job = null,
        BackupRequest? request = null, bool verified = true) =>
        UiAvailability.Evaluate(request ?? Request, plan, current, busy, recovery, job, verified);
}
