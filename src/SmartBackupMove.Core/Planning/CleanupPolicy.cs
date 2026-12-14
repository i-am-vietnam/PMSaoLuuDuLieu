using System.Collections.Immutable;
using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Planning;

public static class CleanupPolicy
{
    public static CleanupEligibility Evaluate(CleanupContext context)
    {
        var reasons = ImmutableArray.CreateBuilder<string>();
        Check(context.MoveFeatureVerified,"Move chưa có đủ bằng chứng native hai volume.");
        Check(context.ManifestIsFull,"Manifest phần/job chưa đầy đủ không đủ điều kiện Move.");
        Check(context.SourceHasSingleLink,"Nguồn có hard link bổ sung.");
        Check(context.SourceHasNoAlternateStreams,"Nguồn có ADS chưa hỗ trợ.");
        Check(context.SourceNotEncrypted,"Nguồn EFS chưa hỗ trợ.");
        Check(context.SourceNotCloudOrReparse,"Nguồn cloud/offline/reparse chưa hỗ trợ.");
        Check(context.Mode == BackupMode.Move, "Chưa chọn rõ chế độ Move.");
        Check(context.MappingId != Guid.Empty, "Thiếu định danh ánh xạ.");
        Check(context.ScanComplete, "Lượt quét chưa đầy đủ.");
        Check(context.CurrentPlanApproved, "Kế hoạch hiện hành chưa được duyệt.");
        Check(context.ManifestDurable, "Manifest chưa được lưu bền vững.");
        Check(context.RecoveryReconciled, "Còn lỗi phục hồi chưa đối soát.");
        Check(context.FileListConfirmed, "Chưa xác nhận danh sách file cụ thể sau sao lưu.");
        Check(context.MappingCommitted, "Ánh xạ chưa commit.");
        Check(context.MappingHasTargetAndContentKey, "Ánh xạ thiếu đích hoặc ContentKey.");
        Check(context.DestinationExistsAndReadable, "Bản đích cuối chưa tồn tại hoặc không đọc được.");
        Check(context.DestinationWithinExpectedRootAndVolume, "Chưa xác nhận đúng root và volume đích.");
        Check(context.SourceIdentityAndContentMatch, "Nguồn chưa khớp định danh và nội dung đã duyệt.");
        Check(context.DistinctFileIdentities, "Chưa chứng minh nguồn và đích là hai file độc lập.");
        Check(context.DifferentVolumes, "Move yêu cầu hai volume khác nhau.");
        Check(context.TestedNtfsVolumes, "Nguồn và đích chưa thuộc phạm vi NTFS đã kiểm thử.");
        Check(context.SourceMetadataSupported, "Nguồn có liên kết hoặc metadata chưa hỗ trợ.");
        Check(context.StableHandlesHeld, "Chưa giữ các handle ổn định chặn ghi và xóa.");
        Check(context.FreshBytesAndHashMatch, "Chưa đối chiếu lại toàn bộ bytes, kích thước và hash trong phiên hiện tại.");
        Check(context.QuarantineIdentityValid, "Chưa xác minh định danh vùng cách ly.");
        Check(context.QuarantineOnSourceVolume, "Vùng cách ly chưa được xác nhận cùng volume nguồn.");
        Check(context.QuarantineOutsideDestination, "Vùng cách ly chưa được xác nhận ngoài cây đích.");
        Check(context.QuarantineTargetAvailable, "Đường dẫn nhận trong vùng cách ly chưa được xác nhận trống.");
        Check(context.JournalIntentDurable, "Ý định chuyển chưa được ghi bền vững vào journal.");
        Check(context.CancellationNotRequested, "Chưa xác nhận không có yêu cầu hủy đang chờ.");
        // Luôn cần phiên xác minh mới. Kết quả policy không cấp quyền thao tác.
        return new(context.MappingId, reasons.Count == 0, reasons.ToImmutable(), true);

        void Check(bool condition, string reason)
        {
            if (!condition)
                reasons.Add(reason);
        }
    }
}
