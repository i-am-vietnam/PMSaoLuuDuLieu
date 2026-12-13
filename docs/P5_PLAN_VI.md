# Kế hoạch P5 — Sao lưu staging → xác minh → commit

Thực hiện P0/P5, SPEC §8 đủ 12 bước và §6.3. P1–P4 đã được xác nhận đạt. Không commit/branch/push/publish, không mở UI, chỉ test fixture có marker. Dùng persistence P4, không thêm dependency hoặc cơ chế trạng thái khác.

## Thiết kế và thứ tự

- [x] Core: plan mang root identities của lượt quét; model kết quả từng file/job; policy bật Backup theo plan current/complete/Backup mode. Test trước.
- [x] Persistence P4: journal cập nhật final path bền vững trước mỗi rename/retry. Job chỉ BackupVerified/ManifestDurable=1 sau PublishAsync (flush+rename), ReadAsync validate và đối chiếu đầy đủ mappings/catalog. Lỗi/hủy giữ job chưa hoàn tất; không cấp cleanup.
- [x] SafeCopyService: (1) ct/roots/volume/chain; (2) giữ nguồn đọc share Read; (3) identity/length/time so plan; (4) CopyIntent commit; (5) staging OperationId.tmp CreateNew; (6) buffer cố định + hash bytes đọc nguồn; (7) flush(true), đóng/mở lại; (8) hash staging so nguồn/plan; (9) giữ chain cha, kiểm volume, journal target và Move false với retry tên phiên bản giới hạn; (10) final đúng staging identity/hash rồi FileCommitted; (11) transaction location/mapping/MappingCommitted; (12) đóng handle, phát kết quả.
- [x] Executor tuần tự, kiểm lại ReuseExisting bytes lúc chạy; ReusePlanned sau MappingCommitted của primary, primary lỗi thì dependency Failed. Tạo toàn bộ journal Planned trước file I/O. Capacity/format trước copy; nguồn không thay đổi. Không API cleanup. Lỗi candidate khi chạy yêu cầu quét/xác nhận lại, không tự tăng số byte chép đã duyệt.
- [x] Test SafeCopyTests trước: conflict/no overwrite; source changed/locked; fault read/write/corruption/out-of-space; occupied name retry; cancel; fake candidate; failed primary; second run zero new; Unicode/path >260; nguồn nguyên; real 1 GiB bounded memory. Journal/manifest fault và async Dispose có test riêng. Fault seam tại I/O thật, không state store giả.
- [x] UI: Backup enabled khi plan current/complete; xác nhận số file mới/byte + roots, sau Yes mới executor mở kho. Dùng await using trong worker executor, không Dispose sync trên UI. Tiến độ/Hủy/kết quả; vô hiệu plan sau chạy. Move/cleanup vẫn khóa, dry-run không tạo kho.
- [x] Build/test toàn solution, safety scan, review độc lập, TASK_05_REPORT.md sáu mục P0; phân biệt lỗi giả lập và I/O thật, in báo cáo.

## Các quyết định

I/O đọc/copy mặc định dùng native handle và FileStream, một BackupFileIO nhỏ cho stream decorator, capacity và rename để test fault. Hash và bytes verification dùng code thật. Session/root leases giữ suốt job và DisposeAsync. Job metadata/catalog P4 là nguồn trạng thái bền vững duy nhất; kết quả in-memory chỉ phục vụ UI.

Chưa làm baseline/version lineage P6, crash recovery/resume P7, restore P8 hoặc Move P9. Staging/final dở được giữ và journal nêu rõ, không xóa. Sau khi rename mà mapping không commit: NeedsRecovery, không báo file thành công.

Kiểm chứng cuối: build 0 warning/error; Core 91 + Integration 207 = 298 pass, 0 fail/skip. Hai ca review root casing/volume đã RED rồi GREEN; lỗi capacity không còn mang BusyOrChanged. Ca 1 GiB thật đạt bound managed memory, giới hạn phép đo và thiếu RED riêng được ghi trong TASK_05_REPORT.md. Review độc lập không có Critical/Important; lỗi Minor đã sửa. Không mở UI hoặc thao tác dữ liệu người dùng.

