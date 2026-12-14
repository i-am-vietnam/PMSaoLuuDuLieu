namespace SmartBackupMove.Core.Models;

public static class MoveFeatures
{
    // Chỉ đổi sau khi toàn bộ native hai volume chạy thật và pass, ghi bằng chứng trong báo cáo.
    public static bool MoveFeatureVerified => false;
}
public sealed record CleanupRequest(string DestinationRoot,Guid JobId,Guid MappingId,string PlanDigest,string QuarantineRoot,
    BackupMode Mode,bool CurrentPlanApproved,bool FileListConfirmed,DateTimeOffset ConfirmedUtc);
public sealed record CleanupResult(bool Succeeded,Guid OperationId,string? QuarantinePath,string? Error);
