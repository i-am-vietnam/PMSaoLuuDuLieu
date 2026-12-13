# Kế hoạch P2 — Scanner, hash và PathGuard

Thực hiện trực tiếp theo P0/P2, dùng executing-plans và TDD; không commit/branch/push, không mở UI, không quét dữ liệu thật. Không triển khai P3–P10.

## Thiết kế

Core thêm IFileScanner, IContentHasher, IByteComparer, IPathGuard, JobProgress và kết quả kiểm tra root; giữ Core không I/O. Infrastructure chứa NativeMethods (Win32 metadata chỉ đọc), WindowsPathGuard, FileScanner, Sha256ContentHasher, StreamingByteComparer. UI chọn root và quét trên worker; tiến độ giới hạn khoảng 10 Hz, hủy bằng CancellationToken, mọi nút ghi/Move giữ khóa.

PathGuard kiểm tra đường dẫn đầy đủ có ranh giới, final path và identity root/ancestor để chặn alias/lồng nhau; từ chối case-sensitive và reparse root. Scanner giữ handle thư mục trong lúc duyệt, liệt kê streaming từng cấp, không theo reparse; mọi lỗi có path làm IsComplete=false. Hash từ stream ổn định, không đọc placeholder/offline. File có ADS/EFS/hard link được ghi lý do không hỗ trợ Move. Marker kho schema 1 phải có StoreId GUID, CreatedUtc UTC, MachineName; thiếu/sai marker thì .smartbackup vẫn được quét như dữ liệu, có cảnh báo. Không tạo kho.

## Bước thực hiện

- [x] Đọc P0/P2, AGENTS, safety, báo cáo P1, hợp đồng và code hiện tại; kiểm tra SDK 10.0.401.
- [x] Test-first hash/comparer: Unicode/rỗng/cùng size-time khác bytes, hủy/lỗi, short reads và file 200 MiB bộ nhớ <50 MiB.
- [x] Test-first PathGuard và scanner: root trùng/lồng/prefix, junction + alias, case-sensitive, ACL, khóa file, identity/hard link/ADS, placeholder, marker, dry-run before/after toàn cây.
- [x] Chạy RED biên dịch được, rồi cài đặt đủ hành vi và chạy GREEN; ghi log thật.
- [x] UI chọn/quét/hủy/progress, không quét lúc mở; hiển thị đầy đủ/thiếu, số file/byte/lỗi/loại trừ/cảnh báo. Không nối planner thật.
- [x] Xóa Infrastructure/Class1.cs khi có lớp thật; cập nhật README.
- [x] Build Debug, test toàn solution, xác nhận IntegrationTests net10.0-windows bằng output + TargetFrameworkAttribute.
- [x] Rà soát độc lập, sửa finding bằng regression RED/GREEN, hoàn tất TASK_02_REPORT.md sáu mục và in báo cáo.

## Theo dõi rủi ro

Native layout/last-error phải đúng và có test Windows thật. ACL/reparse test khôi phục trong finally, trước fixture.Dispose. Không để các ca Skip được tính là pass. Bộ nhớ đo riêng khi test không chạy song song. UI không tự mở nên việc kiểm tra trực quan để người dùng; kiểm tra điều phối async/hủy bằng service test.

## Nhật ký kết quả

- Restore đầu lỗi NU1900 do sandbox chặn NuGet; restore có quyền mạng thành công, không tắt audit/warnings-as-errors. Sandbox cũng chặn metadata ancestor ngoài fixture; test native được chạy trong tiến trình Windows có quyền thông thường, không nâng quyền trong ứng dụng.
- RED stream/path: 5 pass, 11 fail hành vi, 2 skip do lỗi quoting mklink trong harness. Đã sửa quoting; các ca junction cuối chạy thật và pass, không dùng skip làm chứng cứ.
- RED scanner: 17 pass, 12 fail; gồm 11 hành vi scanner stub và 1 sandbox metadata denial. Một lần compile dùng using sai vị trí được sửa trước RED, không tính lỗi build là RED.
- Lần đầu GREEN I/O: 28 pass, 1 fail vì restore ACL fixture chưa đánh dấu descriptor thay đổi. Sửa dùng DirectorySecurity.SetSecurityDescriptorBinaryForm và khôi phục/dọn hai fixture đúng marker từ log. Sau đó 31/31 pass.
- Regression marker schema sai kiểu: RED 1 fail/1 pass, sửa kiểm JsonValueKind trước TryGetInt32.
- Regression offline directory: RED 1 fail, chặn trước enumerate/marker, sau đó pass.
- Review độc lập: sửa đọc marker dưới directory handle ổn định, marker khóa vẫn enumerate siblings, root chain lease giữ ancestor root-volume→leaf suốt scan. Reviewer đã đọc lại và chốt không còn finding actionable.
- RED locked-marker: 1 fail; RED DirectoryReadLease contract: 1 fail; GREEN cuối 36 Integration pass. Test AncestorReplacement trong lúc hash vốn đã pass do NTFS chặn khi leaf mở; P2_RED_ANCESTOR.log không phải bằng chứng RED.
- Toàn solution cuối: Core 55 + Integration 36 = 91 pass, 0 fail, 0 skip. Build Debug cuối 0 warning/error. Metadata MSBuild xác nhận net10.0-windows / Windows / 7.0 (platform version tối thiểu mặc định, không phải OS máy test).
- Không tự mở UI, không dữ liệu thật, không Git mutation. EFS/cloud thật/mount thật chưa test; chỉ bit offline trên fixture được kiểm tra không gọi hasher.
