using SmartBackupMove.Core.Models;

namespace SmartBackupMove.Core.Planning;

public static class PlanText
{
    public static string Action(ActionKind kind) => kind switch
    {
        ActionKind.CopyNew => "Sẽ sao lưu mới",
        ActionKind.ReuseExisting => "Nội dung đã có trong cây đích",
        ActionKind.ReusePlanned => "Chờ bản sao chính trong kế hoạch",
        ActionKind.KeepBothVersion => "Giữ cả hai phiên bản",
        ActionKind.Conflict => "Xung đột — cần quyết định",
        ActionKind.Blocked => "Bị khóa — cần kiểm tra",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
    public static string Verification(VerificationState state) => state switch
    {
        VerificationState.Unverified => "Chưa xác minh",
        VerificationState.BytesEqual => "Bytes đã khớp trong phiên xem trước",
        VerificationState.Mismatch => "Bytes ứng viên khác nguồn",
        VerificationState.Missing => "Ứng viên mất/thay đổi/không đọc được",
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };
}
