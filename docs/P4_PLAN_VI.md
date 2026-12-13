# Kế hoạch P4 — Catalog, journal và manifest

P1/P2/P3 đã được người dùng xác nhận đạt; thực hiện trực tiếp P0/P4, không Git mutation hoặc UI. SPEC §11 là thiết kế đã giao; giữ đúng owner.json P2. Chưa nối vào xem trước/sao lưu, chưa chép dữ liệu.

## Thiết kế

Dùng Microsoft.Data.Sqlite trực tiếp, không ORM; phiên BackupStoreSession giữ khóa writer và lease thư mục suốt vòng đời. Chỉ entry point OpenForBackupAsync được tạo kho; UI/planner không gọi. Marker schema 1 giữ StoreId GUID khác rỗng, CreatedUtc UTC, MachineName.

Core chứa records catalog/manifest và OperationStateMachine thuần, IBackupCatalog/IOperationJournal. Infrastructure chia Storage (session/marker/manifest), Persistence (schema/catalog/journal). DB mở trong session, mỗi thao tác chạy worker, serialize bằng gate; SQLite synchronous API chạy trên worker vì provider không có I/O async thật. SQLite transaction không bao gồm rename filesystem.

Schema v1 đủ bảng SPEC; migration v2 thêm chỉ mục root/path/identity và manifest-durable bookkeeping, không phá dữ liệu. Từ chối version mới trước PRAGMA ghi/migrate. Location phải Committed và cùng root/job/content của mapping, kiểm bằng transaction + FK/constraints. Journal so sánh state hiện tại và commit trước trả về. Không có API cấp quyền cleanup; cờ manifest bền vững chỉ là một điều kiện, CleanupPolicy vẫn khóa mặc định.

Manifest schema 1 độc lập có root identity, request/plan, scan/errors, mọi mapping nguồn và ContentKey/đích/trạng thái xác minh. Validate dữ liệu không tin trước ghi/đọc, chặn traversal/device/reserved name/ADS và staging. File tạm CreateNew, flush(true), rename overwrite:false. Lỗi để lại temp cho recovery, không tự xóa. Store không tái sử dụng hoặc ghi đè vùng quản lý lạ.

## Công việc và kiểm chứng

- [x] 1. Microsoft.Data.Sqlite 11.0.1, CPM + năm lockfile, restore --locked-mode đạt; DECISIONS.md ghi nguồn chính thức.
- [x] 2. Core state table RED 16 fail/9 pass → GREEN 25 pass; model/interfaces thuần.
- [x] 3. Session RED 3 fail/7 pass → GREEN; marker P2 tương thích scanner, writer lock cross-process, unknown store không sửa. Constructor bypass RED 1 → sửa private.
- [x] 4. Catalog RED 7 fail → GREEN; rollback, multiple locations, FK/PRAGMA thực, higher version, v1→v2 giữ roots/jobs/location/mapping/operation. Action branch RED 3 fail → sửa; journal trigger fault không chạy side effect.
- [x] 5. Manifest parser thiếu validation RED 49 fail/15 pass → GREEN 64; read/publish validation, shared content đủ tên, CreateNew/flush/no overwrite, ACL fault. Preview không tạo .smartbackup.
- [x] 6. Review độc lập một lần có 3 Important; RED 13 test tái hiện → sửa và GREEN 15 gồm hồi quy migration/reopen. Full suite 269 pass, 0 fail/skip; build/TFM/static scan lưu log, báo cáo sáu mục P0.

## Điểm cần review

Marker hợp đồng cũ; root/ancestor/reparse và lifecycle session; DB future version không sửa; mapping chỉ location committed; journal transaction trước side effect; manifest untrusted JSON và rename không overwrite. Test chỉ fixture có marker. Không tạo kho trên cây người dùng hoặc nối API vào UI.

## Nhật ký quyết định

- Chọn schema hiện tại v2 để kiểm chứng migration v1 thực sự tăng dần ngay trong P4; v1 là schema nền đủ entity, v2 bổ sung chỉ mục và trạng thái manifest. Không có dữ liệu catalog cũ từ P3.
- Giữ plan này và log test thay cho commit/ledger git vì P0 cấm commit/branch. Không yêu cầu duyệt lại phạm vi P4 đã được giao.
- Review fixed: chính handle database giữ được kiểm attributes/link count; reserve sidecar trước SQLite write; collation WINDOWS_PATH nhất quán Unicode; manifest chặn file–directory collision và shared destination khác key. Hồi quy RED 13 → GREEN, không dispatch review lần hai.
- Các mục reviewer để ngoài phạm vi: coordinator/job finalization P5, token/quarantine P9 và phục hồi mất điện P7 giữ đúng thứ tự SPEC; không mở rộng P4 để làm các phần đó.
