# P9 — Chuyển nguồn vào quarantine, có hoàn tác

Git bắt đầu sạch trên main. Đã đọc P0/P9, SPEC §9.1–9.4, §5.3, §11.4 và báo cáo P8. Ngoại lệ Git của user áp dụng cho P9: test không fail mới commit/push P9, rồi cập nhật hash/push và commit báo cáo. Không force/amend. Hai root chỉ định đều thiếu (đã xác nhận ngoài sandbox); không tạo root/ổ. Native hai volume phải Skip, MoveFeatureVerified=false giữ khóa cả UI và API sản phẩm.

Thiết kế: Move là bước user chọn sau job sao lưu đầy đủ. Không đổi Mode lịch sử của job/manifest Backup; request hiện hành phải chọn Move, xác nhận danh sách/digest sau backup, mapping phải là baseline mới nhất, ManifestDurable=1, schema1 full, không recovery pending. Mỗi file giữ StableFileSession với handle nguồn DELETE|GENERIC_READ/share READ, handle đích read/share READ, root/parent/quarantine leases no-reparse, identity/final paths, metadata/ADS/NTFS và so bytes+hash mới. Token nội bộ gắn session, một lần, không serialize. Journal intent trước rename bằng handle, no replace; mọi lỗi giữ file và trạng thái đối soát rõ.

Quarantine dùng root mới hoặc root có marker hợp lệ gắn StoreId/source identity/quarantine identity; chỉ hỗ trợ ngoài hai cây source/destination để tránh phải thay scanner. Mỗi operation có thư mục GUID riêng. Không xóa hoặc tự dọn quarantine. Hoàn tác được user chọn, native rename ngược no-replace; alternate path chỉ trong source root. UndoIntent lưu đường nhận trước rename để recovery sau crash biết vị trí đúng. Schema v4 thêm cột undo/error vào CleanupOperations cũ, không thêm store trạng thái hoặc đổi owner.json.

- [x] RED policy: thêm gate proof, full manifest và từng điều kiện hardlink/ADS/EFS/reparse; đủ điều kiện vẫn chỉ là đánh giá.
- [x] RED native primitive (TemporaryWorkspace): writer/parent bị chặn, rename qua handle, không replace, token một lần/không serialize/sau dispose vô hiệu.
- [x] RED migration v3→v4 bảo toàn rows; journal intent/undo chỉ sau full durable+proof, không nuốt lỗi.
- [ ] RED forward service (native hai volume): stale mapping, mất/sửa đích, nguồn thay, writer, parent/junction, hủy, crash rename, undo occupied. Test đọc biến SBM_TEST_SRC_ROOT/DST_ROOT; xác minh roots trước tạo GUID child có marker và cleanup đúng child. Khi thiếu root/khác điều kiện: Skip rõ, không thay bằng mock để bật gate.
- [x] RED recovery/undo cục bộ: fixture journal + marker/file thật, no auto khi Inspect, undo/alternate không overwrite, undo crash rồi acknowledge. Thành công SourceQuarantined hiện để undo nhưng không khóa backup mới; pending vẫn khóa.
- [x] UI Move/dọn nguồn chỉ khi proof true (phiên này false). Form xác nhận liệt kê root/volume/file/byte/quarantine và “Dung lượng ổ nguồn CHƯA được giải phóng”. Recovery có undo do user chọn, không tự rename khi mở app.
- [x] Build/toàn suite và rà độc lập; report sáu mục + bảng native chạy/skip, gate false, hash/push. Không commit nếu còn test fail.

Giới hạn chủ động: root quarantine ngoài source/destination; không xóa nguồn/quarantine hoặc thư mục nguồn rỗng. Native primitive trên một volume không chứng minh Move hai volume. Không mở UI/dữ liệu thật. API test nội bộ chỉ vượt gate proof cho fixture native hai volume đã kiểm marker; API sản phẩm luôn dùng gate false cho tới khi đủ bằng chứng thật.

Kết quả cuối: build 0 warning/error; 429 pass, 0 fail, 6 skip (6 mục discovery/14 kịch bản hai volume). Hai root đều thiếu; checklist native hai volume để mở. MoveFeatureVerified=false. Rà độc lập Important intent trước rename đã được RED/GREEN và xác nhận đóng; xem TASK_09_REPORT.md.