# Smart Backup & Move

Ứng dụng C# WinForms chống tạo thêm nội dung trùng trong toàn cây đích, giữ phiên bản khác nội dung và hướng đến phục hồi theo manifest. Giao diện và tài liệu bằng tiếng Việt.

**Trạng thái hiện tại: P9 — Quarantine qua handle và hoàn tác có lựa chọn. MoveFeatureVerified=false.** Xem trước vẫn chỉ đọc, không tạo `.smartbackup`. Sao lưu và recovery dùng catalog/journal/manifest hiện có; khôi phục chỉ đọc kho và ghi vào thư mục trống riêng. Move và dọn nguồn đang khóa vì chưa có bằng chứng native hai volume; recovery có hoàn tác quarantine do người dùng chọn, không ghi đè.

## Yêu cầu

- Windows 11 x64; .NET SDK **10.0.401** (đã kiểm tra trên máy triển khai).
- Template `winforms`, `xunit`; các gói kiểm thử được cố định phiên bản trong `Directory.Packages.props` và lockfile.
- Cần truy cập nuget.org khi restore lần đầu. P4 thêm Microsoft.Data.Sqlite 11.0.1 và native SQLite từ NuGet, không cần cài SQLite hệ thống. Version được quản lý tập trung trong Directory.Packages.props; packages.lock.json khóa cả dependency bắc cầu.

## Build và kiểm thử

Chạy PowerShell trong thư mục dự án:

```powershell
cd 'C:\Users\HUYNH HAU\source\PMSaoLuDuLieu\SmartBackupMove'
dotnet restore SmartBackupMove.sln --locked-mode
dotnet build SmartBackupMove.sln -c Debug
dotnet test SmartBackupMove.sln
```

Kết quả thực tế và ma trận test nằm ở `docs/reports/TASK_01_REPORT.md` đến `TASK_09_REPORT.md`; log RED và log kiểm chứng được giữ tại cùng thư mục (log/TRX không đưa vào Git). IntegrationTests chạy **net10.0-windows**, có test kiểm tra cả TargetFrameworkAttribute lẫn TargetPlatformAttribute. Test I/O chỉ tạo dữ liệu tạm có marker sở hữu; chỉ dọn đúng fixture khi marker và phạm vi khớp. Có test backup thật file 1 GiB và tiến trình con tự kết thúc để tạo tình huống crash/WAL thật; cần đủ dung lượng tạm. Các ca ACL/junction/case-sensitive có thể cần quyền của tiến trình Windows thông thường; sandbox chặn metadata thư mục cha có thể làm test từ chối đúng nguyên tắc an toàn.

## Tự mở giao diện

```powershell
dotnet run --project .\src\SmartBackupMove.WinForms\SmartBackupMove.WinForms.csproj
```

Ứng dụng mở với bảng trống, không tự quét. Bấm **Chọn** để chọn nguồn và đích, rồi **Quét và xem trước**. PathGuard chặn root trùng/lồng nhau/alias và case-sensitive. Bảng kế hoạch thật dùng VirtualMode, có lý do và trạng thái xác minh tiếng Việt, lọc theo loại hành động. Đổi root/bộ lọc/chế độ làm kế hoạch hết hiệu lực, bảng mờ và cần quét lại. **Hủy** yêu cầu dừng giữa các buffer; đóng khi đang làm việc yêu cầu hủy rồi chờ task dừng. Xác minh lại độc lập, Dọn nguồn và Move vẫn khóa.

Khi kế hoạch đầy đủ và còn hiệu lực, **Sao lưu** mở hộp xác nhận nguồn/đích, số file mới và byte cần chép. Chọn Không sẽ không mở/tạo kho. Chọn Có mới tạo/mở `.smartbackup`, khóa một writer và bắt đầu thao tác tuần tự. Nguồn chỉ đọc; file mới đi qua staging riêng theo OperationId, flush xuống đĩa, hash lại staging, đổi tên không ghi đè, hash lại final rồi commit mapping SQLite. Tên bị chiếm được thử tên phiên bản tối đa 10 lần. Ứng viên dùng lại cũng phải so bytes/hash mới khi chạy; nếu không còn khớp thì yêu cầu quét lại thay vì tự chép thêm ngoài dự kiến đã xác nhận.

Bảng kết quả phân biệt file đã commit mapping với **job hoàn tất**: job chỉ hoàn tất khi manifest đã được flush + rename, đọc lại validate và đối chiếu catalog thành công rồi mới đặt ManifestDurable=1. Lỗi manifest giữ các mapping đã commit nhưng job chưa hoàn tất. Sau chạy luôn phải quét lại trước lần Sao lưu tiếp theo. Nếu nguồn và đích cùng volume, hộp xác nhận nêu giới hạn khi volume hỏng.

Baseline gắn với identity root nguồn và đường dẫn tương đối, lấy từ mapping của job hoàn tất gần nhất trong catalog. Nguồn đổi, bản đích baseline còn nguyên: lưu bản nội dung mới hoặc dùng bản đúng bytes đã có, rồi thêm mapping với PreviousMappingId; mapping/manifest cũ vẫn giữ. Nguồn mất file không làm mất bản đích; đổi tên cùng nội dung có thể dùng chung location nhưng có mapping tên mới. Các root khác nhau có lịch sử riêng.

Đích baseline bị đổi identity hoặc hash: **Đích đã bị sửa bên ngoài — cần quyết định**, khóa kế hoạch và giữ mọi bản. Timestamp nguồn mới hơn không giải quyết xung đột. Khi đích bị sửa sau xem trước, executor phát hiện lại, ghi Conflict và đánh dấu location Invalid để xem xét. Khi xem trước, chỉ thể hiện cảnh báo trong plan; không sửa catalog. Chưa có nút tự giải quyết xung đột. Đích baseline mất/không đọc được cần đối soát trước khi chạy tiếp.

Xem trước catalog hiện có dùng chế độ chỉ đọc không tạo WAL/SHM, không lấy writer ghi hoặc migrate. Kho đang có writer, còn WAL/journal chưa đối soát hoặc schema lạ sẽ làm kế hoạch không đầy đủ. Thứ tự job lấy từ catalog, không dựa đồng hồ hệ thống để chọn baseline.

Exception bất ngờ trong executor được báo rõ kèm loại lỗi; trước khi trả kết quả, executor cố ghi operation và job Failed nếu chưa có side effect hoặc NeedsRecovery nếu cần đối soát. Không báo job thành công; nếu ghi trạng thái cũng lỗi thì thông báo kèm lỗi đó. Mapping đã commit được giữ, không tự chạy lại thao tác.

Hủy/lỗi giữ staging hoặc final chưa ghi mapping để đối soát, không tự xóa. Khi chọn đích có công việc chưa xong, ứng dụng chỉ **Inspect** rồi hiện **Công việc chưa hoàn tất** và khóa Sao lưu mới. Nút **Kiểm tra/đối soát kho** mở lại màn hình này. Từng hành động đều yêu cầu xác nhận: nhận file cuối, xác minh staging rồi tiếp tục, bỏ đúng staging thuộc OperationId, hoặc đánh dấu mồ côi và giữ file. Recovery kiểm lại root/volume trước lần ghi đầu tiên và giữ lease; staging được flush thiết bị và hash lại trước commit.

Nếu còn WAL sau crash, chọn **Đối soát kho / checkpoint WAL** để lấy writer lock và để SQLite mở ghi/checkpoint hợp lệ. Inspect đọc DB+WAL qua snapshot tạm riêng có marker, không sửa DB/WAL/SHM gốc; snapshot không phải cơ chế lưu trạng thái recovery. Không xóa/bỏ qua WAL/SHM của kho. WAL hỏng, tail không xác nhận đầy đủ hoặc rollback journal còn dữ liệu làm recovery dừng, cần kiểm tra thủ công; không tự cắt bỏ tail để tiếp tục.

Job lỗi/hủy có mapping đã commit vẫn được liệt kê. Sau khi đối soát từng operation, chọn **Hoàn tất manifest cho phần đã commit**: chỉ xuất mapping có bản đích vừa được đọc toàn bộ và kiểm identity/hash, ghi rõ **job chưa đầy đủ**. Bản đích mất/đổi phải được người dùng xác nhận vô hiệu location trước khi loại khỏi manifest phần. Manifest phần schema 2 có PublicationId riêng; không ghi đè manifest cũ và không đặt ManifestDurable=1. Job được đánh dấu đã đối soát, trạng thái lỗi/hủy vẫn giữ. Baseline vẫn chỉ lấy từ job hoàn tất; manifest phần không cấp quyền Move hoặc dọn nguồn. Cleanup/quarantine hiện chỉ kiểm tra hiện trạng và báo, chưa có hoàn tác trước P9.

Bộ lọc include ngăn cách bằng `;`: `*.pdf;*.docx` chọn tên file ở mọi nhánh; `Đã học/**` chọn dưới nhánh đó. `*`/`?` chỉ trong một thành phần, `**` xuyên thư mục, không phân biệt hoa thường; rỗng chọn tất cả. Lỗi/cloud ngoài bộ lọc vẫn được báo và làm scan không đầy đủ.

Placeholder cloud/offline được liệt kê riêng với thông báo **CHƯA ĐƯỢC SAO LƯU**, kể cả khi đồng thời có ReparsePoint. Không tự mở nội dung hoặc tải về. Thanh tóm tắt tách byte nội dung mới cần chép, byte thực đọc để đối chiếu (cả hai stream) và byte đã có ở đích.

**Lưu báo cáo** dùng SaveFileDialog xuất JSON UTF-8 hoặc CSV UTF-8 có BOM, vô hiệu công thức CSV và escape dấu nháy/dấu phẩy/xuống dòng. Chỉ tạo file mới bên ngoài cả hai cây; từ chối alias, root đổi hoặc thiếu định danh root. Kế hoạch lỗi thiếu định danh chỉ xem trên UI, cần chọn root hợp lệ/quét lại trước khi xuất. Hủy/lỗi trong lúc ghi có thể để lại báo cáo dở bên ngoài hai cây; không ghi đè khi thử lại.

## Khôi phục từ manifest

Bấm **Khôi phục**, chọn file JSON manifest (schema 1 đầy đủ hoặc schema 2 phần đã commit), chọn thư mục trống riêng hoặc nhập tên thư mục mới có thư mục cha tồn tại. Có thể chọn một đường file/cây con; để trống để lấy mọi mapping. Bấm **Xem trước khôi phục** để xem số file/byte, bản nội dung thiếu/khác hash và tên bị chiếm. Thư mục nhận không trống, lồng/trùng nguồn cũ hoặc kho, hoặc đi qua junction/reparse sẽ bị chặn. Nguồn cũ có thể đã mất; restore không yêu cầu còn đọc được nội dung nguồn.

Chỉ sau xác nhận **Khôi phục**, service đọc đúng DestinationRelativePath của từng mapping trong kho, kiểm hash mới bằng handle ổn định, copy vào staging CreateNew trong restore root, flush thiết bị, mở lại hash và so bytes rồi rename không ghi đè. Mỗi tên nguồn có file nhận riêng, kể cả khi nhiều tên cùng một nội dung. Thiếu/đổi bản đích không được thay bằng file cùng tên. Hủy/lỗi giữ staging hoặc final cần kiểm tra, không tự xóa; lần thử tiếp dùng thư mục trống khác.

Kho chỉ được đọc: không BackupStoreSession ghi, không tạo/sửa `.smartbackup`, không checkpoint WAL gốc. Catalog bị mất, đang có writer hoặc cần đối soát vẫn có thể restore bằng manifest và hash bản đích, kèm cảnh báo. Với manifest phần, UI/kết quả luôn ghi **khôi phục từ job chưa đầy đủ**, liệt kê đường nguồn không có mapping; không báo khôi phục toàn bộ. Manifest phần mới lưu danh sách đường thiếu ngay trong JSON. Bản schema2 cũ thử lấy danh sách từ snapshot catalog chỉ đọc; nếu catalog cũng không dùng được thì báo **danh sách chưa xác định**, không đoán từ nguồn hiện tại. Snapshot WAL của bản cũ là bản tạm ngoài kho, dùng cơ chế đọc P7; WAL/SHM gốc không đổi.

LastWriteUtc và Archive/Hidden/ReadOnly/NotContentIndexed được khôi phục khi hỗ trợ; ACL, ADS, EFS, cấu trúc hard link, thời gian tạo/truy cập và thư mục rỗng ngoài manifest chưa bảo toàn. Lỗi metadata có cảnh báo riêng; kết quả bytes từng file vẫn được xác minh. Đã có test vòng backup đầy đủ → restore so mọi đường file/bytes, và backup → kill giữa job → recovery manifest phần → restore đúng phần commit.

## Khả năng đã có

- Ba project sản phẩm, hai project xUnit, reference tách Core/Infrastructure/UI.
- Model dạng record bất biến, collection `ImmutableArray`; ContentKey kiểm tra độ dài và 64 ký tự hex chữ thường.
- `BackupPlanner(createdUtc, planId).Build(request, source, destination)` thuần, thứ tự ordinal, action ID xác định và PlanDigest SHA-256 trên JSON UTF-8 đã sắp xếp. Thời gian và ID do caller cung cấp; dùng lại cùng input cho cùng output.
- Chỉ hash file đích có kích thước thuộc các file nguồn được chọn; lookup ContentKey giữ danh sách location theo ordinal. Đối chiếu bytes bằng handle ổn định trước `ReuseExisting` và giữa nguồn–bản chính trước `ReusePlanned`; thử ứng viên kế nếu mất hoặc khác bytes, báo số bản trùng đích đã xác minh thêm. Staging không làm ứng viên.
- Tên phiên bản theo UTC/hash/ID, tránh tên đã có hoặc được dành trong kế hoạch, giữ phần mở rộng, rút gọn phần tên khi dài.
- Quét thiếu hoặc nguồn thiếu ContentKey hợp lệ thì khóa; mỗi file nguồn có một action.
- CleanupPolicy trả danh sách điều kiện chưa đạt theo SPEC §9.1. Kết quả chỉ là đánh giá, luôn yêu cầu phiên xác minh mới và không cấp quyền Move.
- Scanner liệt kê streaming từng thư mục; không theo reparse point, mọi lỗi có đường dẫn và làm lượt quét không đầy đủ. Metadata lấy bằng handle Windows; nguồn chỉ mở đọc, chặn ghi/xóa trong lúc hash.
- SHA-256 và đối chiếu bytes dùng buffer cố định từ ArrayPool, hỗ trợ CancellationToken; không nạp toàn file vào RAM. UI quét ngoài luồng giao diện và cập nhật tiến độ khoảng 10 lần/giây.
- Hard link, ADS và EFS có lý do khóa Move. Offline/recall được kiểm trước reparse và trước mở entry; `CloudExclusions` riêng, SupportedForMove=false, IsComplete=false. Reparse point thường được loại trừ công khai.
- `.smartbackup` chỉ bị loại khỏi quét khi marker `owner.json` schema 1 có StoreId GUID, CreatedUtc UTC và MachineName hợp lệ. Thiếu/sai marker: giữ như dữ liệu người dùng, quét và cảnh báo. P2 không tạo/sửa marker hay thư mục quản lý.

**ReuseExisting/ReusePlanned trong xem trước chỉ là dự kiến.** P5 kiểm lại bytes trong phiên đọc ổn định rồi mới commit mapping. Primary lỗi thì dependency thất bại. Bằng chứng bytes/hash và ManifestDurable không phải quyền dọn nguồn.

## Thư viện P4

- BackupStoreSession mở/tạo kho khi executor Backup được gọi sau xác nhận; recovery có factory chỉ mở kho hiện hữu theo identity vừa Inspect. Kho có owner.json đúng schema scanner P2 và writer.lock độc quyền suốt phiên; từ chối vùng quản lý lạ, reparse/cloud và marker sai. Xem trước không gọi factory.
- SqliteBackupCatalog lưu roots/jobs/locations/mappings/operations/cleanup journal theo transaction, FK thật; một key có nhiều location. Migration v1→v2→v3 giữ dữ liệu; v3 thêm chứng cứ staging và kết quả đối soát/manifest phần vào chính các bảng cũ. DB version cao hơn không bị hạ hoặc ghi đè. Owner schema 1 không đổi.
- SqliteOperationJournal commit intent trước khi trả về, kiểm state và nhánh action. Bảng Core giữ các chuyển trạng thái hợp lệ. P4 không cấp quyền cleanup hoặc tự chạy lại side effect sau mở kho.
- ManifestStore JSON UTF-8 schema 1 giữ đủ mọi đường dẫn nguồn dù dùng chung nội dung; kiểm input không tin, ghi temp + flush + rename không overwrite. Temp dở giữ cho recovery. Reader hiện giới hạn 128 MiB/depth 32.
- Các API storage chạy I/O trên worker. Executor giữ session đến cuối job bằng **await using / DisposeAsync**; không gọi Dispose đồng bộ trên UI. UI chỉ await task và nhận IProgress. Không có cơ chế trạng thái bền vững song song với catalog/journal P4.

## Chưa triển khai

| Giai đoạn | Chức năng |
|---|---|
| P9 | Move qua handle vào quarantine cùng volume nguồn; phải có chứng cứ native hai volume |
| P10 | Hoàn thiện UI, hiệu năng và hướng dẫn đóng gói |

Không có xóa vĩnh viễn nguồn, ghi đè, mirror hay tự dọn trùng đích. Chỉ bỏ staging được chọn sau kiểm ownership; snapshot SQLite tạm tự dọn đúng các tên cố định trong thư mục riêng có marker. Move chỉ chuyển vào quarantine, chưa giải phóng dung lượng nguồn.

## Tài liệu

- `docs/SPEC_VI.md`: bản sao đầy đủ đặc tả gốc.
- `docs/IMPLEMENTATION_PLAN_VI.md`: SPEC §15–17, nhiệm vụ và tiêu chí bàn giao.
- `docs/SAFETY_RULES_VI.md`: SPEC §4, §8, §9, §10 và 11 quy tắc P0.
- `docs/P1_PLAN_VI.md`: quyết định và tiến độ triển khai P1.
- `docs/P2_PLAN_VI.md`: tiến độ triển khai P2, giới hạn test và quyết định native.
- `docs/P3_PLAN_VI.md`: thiết kế, tiến độ P3 và sửa review cloud P2.
- `docs/P4_PLAN_VI.md`: tiến độ catalog/journal/manifest.
- `docs/P5_PLAN_VI.md`: thứ tự 12 bước, test backup và các giới hạn P5.
- `docs/P6_PLAN_VI.md`: baseline, lịch sử và sửa exception P5.
- `docs/P7_PLAN_VI.md`: recovery có lựa chọn, WAL và manifest phần.
- `docs/P8_PLAN_VI.md`: khôi phục chỉ đọc kho, test vòng khép kín và Git.
- `docs/P9_PLAN_VI.md`: phiên handle/token, quarantine, hoàn tác và giới hạn kiểm thử hai volume.
- `docs/DECISIONS.md`: dependency và các quyết định storage P4.
- `AGENTS.md`: quy tắc bắt buộc cho các phiên tiếp theo, yêu cầu báo cáo sáu mục.

Mỗi phiên chỉ làm một nhiệm vụ; P8 cần review đạt trước P9. Riêng phiên P8, người dùng cho phép init/main, commit và push baseline P1–P7 cùng P8 đến remote chỉ định; không force push hoặc rewrite. Các phiên sau tuân thủ quyền Git được giao trong phiên đó. Agent không tự mở UI hoặc thử trên dữ liệu người dùng. Đã kiểm thử fixture NTFS cục bộ; EFS thật, cloud provider thật, mount point, rút ổ vật lý và UI trực quan còn cần kiểm tra riêng, xem các báo cáo.
