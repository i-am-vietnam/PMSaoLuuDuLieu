namespace SmartBackupMove.Core.Models;

public static class MoveFeatures
{
    // Native hai volume đã chạy đủ, 0 fail/skip; bằng chứng: docs/reports/TASK_09_NATIVE_REPORT.md, Sửa sau review.
    public static bool MoveFeatureVerified => true;
}
public sealed record CleanupRequest(string DestinationRoot,Guid JobId,Guid MappingId,string PlanDigest,string QuarantineRoot,
    BackupMode Mode,bool CurrentPlanApproved,bool FileListConfirmed,DateTimeOffset ConfirmedUtc);
public sealed record CleanupResult(bool Succeeded,Guid OperationId,string? QuarantinePath,string? Error);
