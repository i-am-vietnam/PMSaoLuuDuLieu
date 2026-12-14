# P10 — Kế hoạch hoàn thiện UI, hiệu năng và đóng gói

> Thực hiện bằng executing-plans và các phần độc lập giao agent theo dispatching-parallel-agents. SPEC: docs/SPEC_VI.md §15 nhiệm vụ 10; P0/P10 trong ../PROMPTS_CODEX_THEO_GIAI_DOAN.md và sáu bổ sung review của người dùng.

Git bắt đầu sạch. Giữ nguyên mọi hàng rào Backup/Restore/Move; không chạy UI hoặc dữ liệu thật, không thêm dependency. Test I/O và benchmark chỉ trong fixture mới có marker; dọn đúng fixture. Native hai volume dùng đúng hai test root đã cấp; Move đã được kiểm chứng, cờ hiện true. Chỉ commit/push cuối khi toàn bộ test không fail.

- [x] Root: RED PlanningService dừng sau một bản bytes-equal; báo riêng các hash candidate chưa đối chiếu. Cập nhật Core evidence/summary, UI và export không trình bày chúng là duplicate đã xác minh.
- [x] Root: RED so bytes + SHA-256 hai stream trong một lượt, gồm collision, short read, hủy, số bytes thực đọc. Tích hợp ReuseExisting, giữ identity trước/sau và catalog/manifest/journal.
- [x] Restore: RED copy/hash + đối chiếu/hash staging một lượt, đủ identity trước/sau; giữ xác minh final. RED staging do chính lần restore tạo, không tự xóa, token/identity/parent no-reparse trước user cleanup; UI liệt kê lỗi/staging và xác nhận riêng.
- [x] UI: RED logic trạng thái nút tách Form; plan hết hiệu lực/recovery/busy/Move phải khóa đúng. Giữ VirtualMode, throttle và hủy trong vòng đọc; đồng bộ chuỗi trạng thái Move. CSV UTF-8 chặn công thức/JSON có hồi quy.
- [x] Benchmark: test fixture marker/biên/cancel/free-space trước code; harness tạo 100.000 file có nhiều trùng và >=4GiB nếu đủ chỗ; đo scan/plan/backup/restore/Inspect, bộ nhớ và máy thật. Không coi downscale là hoàn thành benchmark 100k.
- [x] Docs: PERFORMANCE_VI.md, HUONG_DAN_SU_DUNG.md, KIEM_THU_THU_CONG_VI.md; README trạng thái cuối và T01–T25. Ghi rõ giới hạn ACL/ADS/EFS/cloud/mất điện/UI chưa bấm.
- [x] Root: build Release, toàn suite/native hai volume, round-trip và publish win-x64 framework-dependent vào artifacts/ ignore; .NET Desktop Runtime 10 cần cài. Không đưa output build vào Git.
- [x] Rà độc lập, TASK_10_REPORT.md sáu mục với output thực, bảng T01–T25; build/test/benchmark/publish đã đạt. Commit chức năng đã push, hash/kết quả trong TASK_10_REPORT. Commit cập nhật báo cáo là bước Git cuối, không force/rewrite.

Quyền sở hữu: root Planning/Backup/shared stream helper/export/Core planning models/report/Git; agent restore Restore/* + RestoreModels/RestoreForm/tests; agent UI MainForm/UI state/docs user/README; agent performance tools/scripts/tests benchmark/performance docs. Mọi build/test được root điều phối tuần tự để không tranh DLL. Không agent nào commit hoặc chạy app.
