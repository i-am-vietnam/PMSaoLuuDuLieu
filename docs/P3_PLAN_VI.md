# Kế hoạch P3 — Xem trước trên dữ liệu thật

Đặc tả: P0/P3 trong file prompt tại thư mục cha; SPEC §6, §7.2, §13, §14.1. P1/P2 đã được người dùng xác nhận review đạt. Thực hiện trực tiếp bằng executing-plans/TDD, không Git mutation, không mở UI, không dữ liệu thật.

## Thiết kế và các bước

- [x] Sửa review P2 trước: EntryClassifier thuần kiểm cloud trước reparse; test 12 tổ hợp thuộc tính file/thư mục. CloudExclusions riêng, SupportedForMove=false, IsComplete=false, UI báo chưa sao lưu.
- [x] Core: bằng chứng snapshot/VerificationState, danh sách location ordinal, chống staging, summary riêng và digest chứa request/bằng chứng. Thiếu chứng cứ không công nhận reuse.
- [x] Infrastructure: hash đích theo tập Length nguồn; đối chiếu qua handle ổn định, kiểm root/identity/length/time/cloud, thử ứng viên kế. Không ghi trong hai cây.
- [x] Test trước: T01/T02/T04/T05/T07/T16/T25, hash giả, mất ứng viên, xung đột thư mục rỗng, filter và invalidation. Có log RED đúng hành vi.
- [x] UI: plan thật VirtualMode, filter/action filter, hết hiệu lực làm bảng mờ, cloud riêng, 3 số byte; thực thi/Move vẫn khóa. Không tự mở UI.
- [x] CSV/JSON UTF-8: CreateNew ngoài hai cây, giữ lease root/output và kiểm identity, chặn công thức CSV. Hồi quy missing identity/root thay/junction đạt.
- [x] Build 0 warning/error; 145 test pass, 0 fail/skip, IntegrationTests net10.0-windows. Review độc lập đã đóng findings; TASK_03_REPORT.md đúng sáu mục P0.

## Quyết định

Filters là các glob include trên relative path dùng '/' hoặc '\\', không phân biệt hoa thường; '*' và '?' trong một thành phần, '**' xuyên thư mục. Rỗng là chọn mọi file. Quét nguồn vẫn báo lỗi/cloud ngoài filter thay vì giấu chứng cứ thiếu. P3 không tạo catalog/manifest/staging.

Byte đã đọc để xác minh là số bytes đọc thực tế từ cả hai stream đối chiếu; không cộng vào byte nội dung mới hay byte đã có. Số bản trùng đích là các bản thêm đã đối chiếu bằng bytes, không chỉ cùng hash. Bằng chứng kế hoạch không phải quyền dọn nguồn; P5/P9 phải xác minh mới.

Sau review: chặn ancestor cloud trước metadata/đi xuống, giữ CloudExclusions nếu cloud xuất hiện sau scan. Root inspection chạy worker. Xuất báo cáo thiếu root identity hoặc root đổi bị từ chối; không thể dùng kế hoạch lỗi để vượt kiểm tra alias.
