# Kế hoạch P7 — Phục hồi có lựa chọn và hủy an toàn

Thực thi P0/P7, SPEC §11.4 và ba bổ sung review. Không Git mutation, không UI tự mở, chỉ fixture có marker; dùng TDD và triển khai trực tiếp. Không đổi owner.json/dependency. Baseline vẫn chỉ từ job hoàn tất; manifest phần không tự cấp baseline/cleanup, phân tích trong báo cáo.

- [x] Test RED schema v2→v3 bảo toàn roots/jobs/mappings/operations; v3 bổ sung bằng chứng operation (key, metadata, staging identity, previous mapping), resolution và partial publication trong catalog/journal hiện có. Không parallel state store.
- [x] Test child process bị kill thật tại CopyIntent, giữa copy, StagingVerified, sau rename, sau mapping; service mới Inspect chỉ đọc, tree/bytes không đổi, không tự tiếp tục/xóa. Persist key trước staging và stage identity trước Copying; hook I/O checkpoint cho test.
- [x] Inspect đọc cả WAL hợp lệ không tạo/sửa sidecar trong kho gốc; metadata giữ ổn định, kiểm volume/root. Writer lock chỉ ở các hành động rõ ràng. Reconcile mở existing store ghi, SQLite checkpoint WAL hợp lệ, không xóa/bỏ qua WAL/SHM. Test crash có WAL → preview khóa → inspect không sửa → reconcile → preview đọc đầy đủ.
- [x] Recovery hành động user chọn: adopt final đúng OperationId/stage identity/key và đọc toàn bộ bytes đích để hash lại; verify staging rồi commit không overwrite; discard chỉ đúng staging bằng handle sau kiểm identity; orphan giữ file. Legacy thiếu chứng cứ không tự adopt/delete. Mapping thiếu file chỉ Invalid khi đối soát được chọn.
- [x] Job lỗi/hủy có mappings phải hiện riêng. FinalizePartialManifest xác minh lại các bản đích, chỉ xuất mappings còn hợp lệ, schema partial rõ chưa đầy đủ, flush+rename+read validate rồi catalog ghi publication. Full ManifestDurable vẫn 0, không đổi thành job đầy đủ; không tự làm lúc mở app. Nếu có manifest chẩn đoán cũ thì tạo publication mới, không ghi đè.
- [x] Kho có recovery chưa giải quyết khóa Backup ở service/planner/UI; resolved persisted. Pending cleanup/quarantine chỉ kiểm/hiển thị, giữ Move khóa đến P9. Không resume cleanup theo suy đoán.
- [x] UI form Công việc chưa hoàn tất, chỉ Inspect khi chọn/mở root đã biết; nút đối soát và action có xác nhận riêng. FormClosing cancel/await không Wait/Result, session await using.
- [x] Build/toàn suite và review độc lập cuối; TASK_07_REPORT.md đúng 6 mục, bảng điểm gián đoạn/trạng thái sau restart/test, I/O thật vs fault injection, quyết định baseline theo từng file và giới hạn.

Ruling: v3 cần lưu key và identity staging vì journal v2 chỉ có identity nguồn; không đủ chứng cứ nhận lại final khi nguồn đã thay đổi. Mapping/manifest cũ giữ nguyên. Partial manifest có publication riêng, không ghi đè manifest job cũ. Với WAL thiếu chứng cứ đọc an toàn, fail-closed; không dùng immutable để bỏ qua WAL chưa áp dụng.

