# P8 — Khôi phục từ manifest

Mốc P1–P7 đã commit/push main: 8287952313d2805e4286c1a1b7cce45158d16828. P0/P8 và bổ sung review là phạm vi được giao; Git theo ngoại lệ của người dùng. Triển khai trực tiếp trong workspace này, không tạo nhánh/worktree phụ, không mở UI, không thêm dependency hoặc Move.

Thiết kế: dùng ManifestStore chung để đọc/validate manifest theo đường dẫn mà không mở BackupStoreSession. RestoreService có PreviewAsync và RestoreAsync, model bất biến trong Core; WinForms có form Khôi phục riêng. Nguồn restore là DestinationRoot ghi trong manifest, kiểm identity/no-reparse và hash từng mapping; restore root phải mới/trống và tách khỏi cả nguồn cũ/đích kho. Staging CreateNew ngay trong restore root, flush + mở lại hash/so bytes, rename không overwrite, kiểm final. Không ghi kho, không writer lock, không checkpoint WAL gốc; cảnh báo catalog cần đối soát nhưng vẫn restore bằng manifest. Metadata UTC/thuộc tính hỗ trợ áp trên handle staging sở hữu, phần không bảo toàn được có cảnh báo.

Manifest phần mới ghi thêm OmittedSourceRelativePaths tùy chọn từ toàn bộ operations của job, không đổi schema/owner/catalog. Bản schema2 cũ thiếu field: thử đọc catalog chỉ đọc hiện có để liệt kê, không đủ chứng cứ thì báo danh sách chưa xác định, tuyệt đối không nói phục hồi toàn bộ. Kết quả và UI phân biệt tất cả file đã chọn phục hồi đạt với job ban đầu đầy đủ. Trường bổ sung được validate đường dẫn/không giao với mappings. Không suy diễn đường thiếu bằng quét nguồn thật.

- [x] Test RED: vòng backup đầy đủ → restore cả cây path+bytes (Unicode/rỗng/trùng rải rác); 3 tên chung nội dung tạo 3 file; metadata; lọc một file/cây con.
- [x] Test RED: missing/hash sai không dùng file cùng tên; manifest rooted/traversal; restore root không trống/lồng/alias/junction; rename bị chiếm không overwrite; hủy/lỗi để staging và không thành công.
- [x] Test RED: ManifestStore đọc schema1/2 không session ghi, kho bị writer lock vẫn đọc manifest được; WAL crash không được sửa/checkpoint; catalog mất vẫn restore.
- [x] Test RED: backup → CrashHost kill sau mapping → recovery manifest phần → restore đúng phần commit, liệt kê đường thiếu; legacy partial không field có fallback/cảnh báo rõ.
- [x] Cài đặt service/UI tối thiểu cho các test đạt; UI preview, xác nhận và hủy/đóng bất đồng bộ.
- [x] Build, toàn solution, rà an toàn/diff; báo cáo sáu mục và bằng chứng thật. Commit P8: khoi phuc rồi push không force; ghi hai hash/kết quả push. Hash commit P8/kết quả push được cập nhật sau push bằng commit tài liệu riêng, không amend/rewrite, để tránh tự tham chiếu hash.

Review focus: manifest không tin cậy; nguồn cũ có thể đã mất; read-only kho ngay khi WAL/writer bận; race chiếm tên/đổi cha; partial không đồng nghĩa full restore. Mỗi mục phải có test trước triển khai.
