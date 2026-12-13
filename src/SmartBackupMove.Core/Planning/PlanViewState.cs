using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Planning;

public sealed class PlanViewState
{
    public BackupPlan? Plan { get; private set; }
    public bool IsCurrent { get; private set; }
    public void Set(BackupPlan plan) { Plan = plan; IsCurrent = true; }
    public void Invalidate() => IsCurrent = false;
    public void RequestChanged(BackupRequest request)
    {
        if (Plan is { } plan && (plan.Request.SourceRoot != request.SourceRoot ||
            plan.Request.DestinationRoot != request.DestinationRoot || plan.Request.Mode != request.Mode ||
            !plan.Request.Filters.SequenceEqual(request.Filters)))
            IsCurrent = false;
    }
}
