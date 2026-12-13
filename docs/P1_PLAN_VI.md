# Kế hoạch thực hiện P1 — Bộ khung và planner mô phỏng

> Thực hiện trực tiếp bằng skill superpowers:executing-plans, từng bước có kiểm chứng.

**Mục tiêu:** Hoàn thành Nhiệm vụ 1, mốc A theo SPEC; không làm P2–P10.
**Kiến trúc:** Core thuần nhận snapshot trong bộ nhớ; Infrastructure chỉ có project tham chiếu Core; WinForms trình bày ví dụ. Không có I/O dữ liệu người dùng.
**Công nghệ:** SDK 10.0.401, net10.0 / net10.0-windows, WinForms, xUnit từ template có sẵn.
**Đặc tả:** SPEC_VI.md §2, §4, §6, §7.2, §9.1, §14.1, §15 Nhiệm vụ 1 và prompt P1 tại thư mục cha.

## Ràng buộc

- Không commit, branch, push, publish, tự mở UI; không tạo worktree (dự án mới chưa có Git).
- Chỉ dùng dependency kiểm thử từ template. Không scanner, SQLite, P/Invoke hoặc thực thi sao lưu.
- Tên mã tiếng Anh; UI và tài liệu tiếng Việt. Nullable/implicit usings/warnings-as-errors bật.
- Mỗi nguồn có đúng một action; ReusePlanned trỏ action chính; scan thiếu khóa kế hoạch.
- CleanupPolicy chỉ đánh giá, không cấp token/quyền thực thi; UI dọn nguồn luôn khóa ở P1.

## Các quyết định triển khai

- `BackupPlanner(DateTimeOffset createdUtc, Guid planId).Build(BackupRequest, ScanResult, ScanResult)` nhận thời gian và ID từ caller. Action ID và mã tên phiên bản suy ra ổn định từ plan ID + thứ tự nguồn ordinal.
- `ContentKey` validate constructor; các collection dùng ImmutableArray để tránh thay đổi input/kế hoạch sau khi tạo.
- `PlanDigest` SHA-256 của JSON UTF-8 gồm request, snapshot, root identity, kết quả scan và action đã sắp xếp ổn định. Không dùng timestamp hệ thống trong Core.
- Xung đột tên kiểm tra cả đường dẫn đích có sẵn và đường dẫn đã dành cho action trước; dùng ConflictPolicy tạo hậu tố UTC/hash/ID, giữ extension.
- ReuseExisting ở P1 là dự kiến, UI luôn ghi chưa đối chiếu bytes. P3 mới thực hiện xác minh thật.

## Các bước và kiểm chứng

- [x] Đọc hai tài liệu, kiểm tra SDK/template, xác nhận thư mục chỉ có hai tài liệu.
- [x] Tạo solution .sln, global.json, cấu hình chung, 3 project sản phẩm và 2 test project; reference theo §14.
- [x] Viết model/hợp đồng và stub biên dịch được; viết test trước cho chín hành vi P1, ContentKey, scan thiếu, thứ tự/digest, tên phiên bản bị chiếm và từng điều kiện CleanupContext.
- [x] Chạy test RED: phải build được và fail vì hành vi còn thiếu, lưu output vào docs/reports.
- [x] Cài đặt BackupPlanner, ConflictPolicy, CleanupPolicy; chạy test GREEN.
- [x] Viết fixture TemporaryWorkspace có marker, xác nhận path trong vùng tạm và không dọn nếu marker sai; kiểm thử riêng.
- [x] Tạo MainForm/Designer/resx, ví dụ trong bộ nhớ đủ ba tình huống, nút thực thi disabled, không tự mở form.
- [x] Build Debug toàn solution, test toàn solution; rà code nguy hiểm và checklist P1. Review độc lập trước bàn giao.
- [x] README, báo cáo TASK_01_REPORT.md đúng sáu mục, ma trận các test liên quan và giới hạn chưa kiểm tra UI thủ công.

## Trọng tâm rà soát

1. Scan thiếu ở một trong hai cây: mọi action Blocked, không thực thi.
2. Cùng hash chưa phải chứng cứ bytes: ghi trạng thái chưa xác minh trong UI, không mở quyền dọn nguồn.
3. Thứ tự liệt kê khác nhau và bộ lọc khác nhau: thứ tự action ổn định, digest gắn request.
4. Tên phiên bản bị chiếm / quá dài: tránh mọi tên đã dành, giới hạn thành phần tên, giữ extension nếu có thể.
5. Collection và ContentKey không hợp lệ: snapshot bất biến, constructor từ chối hash sai.

## Nhật ký

- Quyết định: thực hiện ngay theo SPEC §18 và yêu cầu người dùng; không thêm bước xin duyệt lựa chọn đã được chốt.
- Môi trường: dotnet --list-sdks = 10.0.401; template winforms và xunit có sẵn.
- RED Core: 53 ca, 52 thất bại hành vi, 1 đạt; log P1_RED.log. Lần restore đầu báo NU1900 do mạng NuGet; restore có quyền mạng sau đó thành công, không tắt audit/warnings-as-errors.
- GREEN Core: 53 đạt. Sửa assertion so sánh ImmutableArray để so phần tử thay vì backing array; không sửa thuật toán để chiều lỗi assertion.
- Fixture RED: 2 thất bại vì thư mục chưa được tạo; GREEN: 2 đạt.
- Build lần đầu phát hiện CS8669 trong file Designer; thêm #nullable enable theo yêu cầu compiler. Build sau đó 0 warning/error.
- Toàn solution trước review: 55 đạt, 0 thất bại, 0 bỏ qua. Review độc lập đang thực hiện.
- Review: 1 finding P2 về normalize destination trước kiểm tra scan thiếu. Thêm regression hai trường hợp (scan đầy đủ/thiếu), RED 2 fail; sửa trả đủ action Blocked với lý do rõ. Reviewer đã đọc và xác nhận giải quyết.
- Kiểm chứng cuối: Core 55 + Integration 2 = 57 đạt, 0 thất bại, 0 bỏ qua; build Debug 0 warning/error. API nguy hiểm ở src: 0; Core filesystem: 0; chỉ fixture có Directory.Delete sau kiểm tra marker/phạm vi. Bản sao SPEC khớp (bỏ qua newline cuối).
