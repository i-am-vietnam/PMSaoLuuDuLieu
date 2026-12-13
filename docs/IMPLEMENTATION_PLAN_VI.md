## 15. Kế hoạch triển khai chi tiết

**Mục tiêu:** Có ứng dụng WinForms xem trước và sao lưu chống trùng toàn cây; hoàn thành khả năng khôi phục và các kiểm thử an toàn trước khi bật Move.  
**Kiến trúc:** Core quyết định hành động; Infrastructure thực thi và lưu trạng thái; WinForms trình bày kế hoạch và nhận xác nhận.  
**Công nghệ:** C#, .NET 10, WinForms, SHA-256, System.Text.Json, Microsoft.Data.Sqlite, xUnit.  
**Đặc tả:** Mục 1–14 trong chính tài liệu này.  
**Cách thực hiện:** Làm từng nhiệm vụ, kiểm thử đúng hành vi rồi mới chuyển bước. Có thể dùng kỹ năng executing-plans/subagent-driven-development nếu môi trường hỗ trợ và phù hợp; tài liệu này không cho phép tự commit, push hoặc thao tác dữ liệu người dùng.

Ràng buộc xuyên suốt: không ghi đè dữ liệu, không tự dọn nguồn, dry-run không ghi nguồn/đích, không suy ra bằng nhau từ timestamp, chưa đủ chứng cứ thì giữ nguồn. Các kiểm thử I/O chỉ dùng dữ liệu tự sinh trong thư mục thử nghiệm có marker; mọi fixture tự dọn phải xác nhận đúng thư mục do test tạo.

Năm nhóm phải được chú ý khi review: đường dẫn alias/reparse; thay file giữa kiểm tra và thao tác; chỉ mục cũ; crash giữa filesystem và SQLite; đặc tính file chưa được sao lưu. Mỗi nhóm có nhiệm vụ và ca kiểm thử tương ứng dưới đây.

### Nhiệm vụ 1 — Bộ khung và kế hoạch mô phỏng chạy được

**File:** Các file cấu hình gốc; ba `.csproj` sản phẩm; hai `.csproj` kiểm thử; `Program.cs`, bộ `MainForm.*`; các model cơ bản; `BackupPlanner.cs`; `ConflictPolicy.cs`; `CleanupPolicy.cs`; `BackupPlannerTests.cs`; `ConflictPolicyTests.cs`; `CleanupPolicyTests.cs`; tài liệu trong `docs/`.

**Đầu vào/đầu ra:** Nhận snapshot mô phỏng có ContentKey; `BackupPlanner.Build(...)` trả kế hoạch xác định được, không truy cập filesystem. `CleanupPolicy.Evaluate(...)` trả các lý do bị khóa. Chưa có BackupExecutor hoạt động.

- [ ] Kiểm tra .NET SDK 10 và template WinForms; nếu thiếu thì báo đúng thành phần thiếu, không tự cài toàn hệ thống.
- [ ] Tạo solution, reference theo `WinForms -> Core + Infrastructure`, `Infrastructure -> Core`; project test tham chiếu phần cần kiểm tra. Không tạo liên kết ngược vào UI.
- [ ] Viết test `SameContentDifferentFolders_ReusesExisting`: nguồn và đích khác thư mục, cùng ContentKey đã xác minh trong fixture → một `ReuseExisting`, không `CopyNew`.
- [ ] Viết test `SamePathDifferentContent_KeepsBoth`: khác ContentKey → `KeepBothVersion`, không overwrite.
- [ ] Viết test `SameSizeAndTimeDifferentHash_IsNotDuplicate`: không tái sử dụng.
- [ ] Viết test `TwoNewSourcesSameContent_HaveOnePrimary`: một `CopyNew`, một `ReusePlanned` phụ thuộc action đầu.
- [ ] Viết test `DefaultCleanup_IsBlocked`: chưa có chứng cứ phiên ổn định → `Eligible=false`.
- [ ] Chạy nhóm test để thấy thất bại đúng vì hành vi chưa có; không chấp nhận lỗi restore/build làm bằng chứng test hành vi thất bại.
- [ ] Viết planner tối thiểu và UI chỉ có nút “Nạp ví dụ và xem kế hoạch”; dữ liệu mẫu ở bộ nhớ.
- [ ] UI hiển thị đủ ba tình huống: trùng khác thư mục, nội dung mới, xung đột nội dung. Các nút thực thi/Move chưa được bật hoặc nối với dịch vụ thật.
- [ ] Chạy build và toàn bộ test; ghi số test, kết quả thực tế và các chức năng chưa có trong README.

**Nghiệm thu:** Mở UI được khi người dùng tự chạy; ví dụ tạo đúng kế hoạch; không quét ổ thật, không tạo kho đích, không có đường gọi xóa nguồn.

### Nhiệm vụ 2 — Scanner, hash và kiểm tra ranh giới

**File:** `IFileScanner.cs`, `IContentHasher.cs`, `IByteComparer.cs`, `IPathGuard.cs`; các file tương ứng trong `Infrastructure/FileSystem/`; `FileScannerTests.cs` và các test đường dẫn/hash.

**Đầu vào/đầu ra:** `ScanAsync(...)` trả ScanResult có lỗi và IsComplete; `ComputeAsync(...)` xử lý stream; `AreEqualAsync(...)` đối chiếu bytes. PathGuard kiểm tra root trước khi scanner đi vào cây.

- [ ] Viết test trên fixture cho tên tiếng Việt, file rỗng, khác hash nhưng cùng size/time, nhánh đích khác đường dẫn nguồn.
- [ ] Viết test `NestedRoots_AreRejected`, `PrefixSibling_IsNotChild`, `Junction_IsNotFollowed`, `UnreadableBranch_MakesScanIncomplete`.
- [ ] Kiểm thử file bị khóa và hủy giữa đọc: trả trạng thái rõ ràng, không lưu hash dở.
- [ ] Cài đặt liệt kê streaming, lấy identity và đọc có giới hạn bộ nhớ; một số ít luồng I/O, mặc định một luồng sao chép về sau.
- [ ] Chạy test và xác nhận dry-run không thay đổi danh sách file, kích thước hoặc bytes trong hai root fixture; cache chỉ ở vùng ứng dụng/test riêng.
- [ ] Nối nút quét với root người dùng tự chọn khi sử dụng ứng dụng; không tự quét lúc khởi động.

**Nghiệm thu:** Có báo cáo quét đầy đủ/không đầy đủ chính xác; không lặp vô hạn qua liên kết; hủy không làm UI treo.

### Nhiệm vụ 3 — Chỉ mục và planner dùng dữ liệu thực đã quét

**File:** `BackupPlanner.cs`, `ConflictPolicy.cs`, `BackupPlan.cs`, `PlannedFileAction.cs`; test tương ứng.

**Đầu vào/đầu ra:** Planner nhận ScanResult của cả hai cây, trả action và quan hệ phụ thuộc; phase xác nhận ứng viên gọi byte comparer trước khi action được thực thi như tái sử dụng thành công.

- [ ] Viết test cho trùng tên khác thư mục, khác tên cùng nội dung, nhiều bản đích trùng, nhiều file nguồn trùng trong một job.
- [ ] Viết test `IncompleteScan_BlocksExecution`, `StagingFile_IsNeverReuseTarget`, `MissingCandidate_DoesNotAuthorizeCleanup`.
- [ ] Cài đặt bảng tra ContentKey → danh sách location; chọn location theo thứ tự ổn định và tạo tên phiên bản không ghi đè.
- [ ] Gắn PlanId/PlanDigest với request và action; thay root/bộ lọc làm mất hiệu lực xác nhận cũ.
- [ ] Hiển thị lý do từng action bằng tiếng Việt; tách byte nội dung mới, byte cần đọc để xác minh và byte đã có, không cộng sai “dung lượng tiết kiệm”.
- [ ] Chạy toàn bộ test Core và test tích hợp scanner → planner trên fixture.

**Nghiệm thu:** Tình huống `D:\ThuMucUSB2\Đã học\BaiTap.pdf` và `G:\Ổ D\MucRon\Đã học\BaiTap.pdf` có bytes giống nhau tạo tái sử dụng dù đường dẫn tương đối khác.

### Nhiệm vụ 4 — Catalog, manifest và nhật ký bền vững

**File:** `IBackupCatalog.cs`, `IOperationJournal.cs`, `SqliteBackupCatalog.cs`, `SqliteOperationJournal.cs`, `ManifestStore.cs`, `CatalogRecoveryTests.cs`.

**Đầu vào/đầu ra:** Catalog lưu các entity ở mục 11, giao dịch ánh xạ; journal ghi intent trước side effect; ManifestStore xuất/đọc schema version 1.

- [ ] Thêm Microsoft.Data.Sqlite phiên bản tương thích sau khi xác minh nguồn chính thức, khóa dependency và ghi lại quyết định.
- [ ] Viết test giao dịch thất bại không để lại mapping trỏ location chưa commit.
- [ ] Viết test nhiều location chung ContentKey vẫn hợp lệ; schema mới không tự phá schema cũ.
- [ ] Viết test manifest giữ đủ mọi đường dẫn nguồn khi dùng chung một bản nội dung.
- [ ] Viết test từ chối manifest có `..`, đường dẫn tuyệt đối, schema không hỗ trợ hoặc field bắt buộc bị thiếu.
- [ ] Cài đặt marker sở hữu kho và kiểm tra tên `.smartbackup` bị chiếm; không tự ghi đè.
- [ ] Chạy test với lỗi ghi manifest/journal giả lập: công việc không được mở bước dọn nguồn.

**Nghiệm thu:** Đóng/mở lại vẫn đọc được kế hoạch/kết quả; manifest độc lập đủ thông tin để restore; mất chỉ mục không được biến thành lý do xóa dữ liệu.

### Nhiệm vụ 5 — Sao lưu qua staging, xác minh và commit

**File:** `SafeCopyService.cs`, `BackupExecutor.cs`, các model kết quả; `SafeCopyTests.cs`.

**Đầu vào/đầu ra:** `ExecuteAsync(...)` chỉ ghi nội dung mới/phiên bản và mappings; không nhận quyền dọn nguồn. Kết quả từng action nêu thành công, lỗi, hủy hoặc cần quét lại.

- [ ] Viết test đích đã có nội dung khác vẫn nguyên bytes; phiên bản mới chỉ xuất hiện khi xác minh đạt.
- [ ] Viết test sửa nguồn trước thực thi → `NeedsRescan`; nguồn đang ghi → giữ nguồn và báo lỗi.
- [ ] Viết test lỗi đọc/ghi, hash staging lệch, hết dung lượng giả lập, tên cuối bị chiếm, hủy khi đang chép.
- [ ] Thực hiện chuỗi mục 8, flush và mở lại kiểm tra; commit không ghi đè.
- [ ] Viết test ứng viên trùng có hash fixture giống nhưng bytes khác → không tái sử dụng; điều này kiểm tra không tin hash/cache một cách mù quáng.
- [ ] Chỉ thêm location vào tập có thể tái sử dụng sau commit; kiểm thử action phụ thuộc khi bản chính lỗi.
- [ ] Chạy nhóm SafeCopy và toàn bộ test; đo bộ nhớ không tăng theo kích thước toàn file.

**Nghiệm thu:** Sao lưu không thay đổi bytes nguồn; mọi file được báo thành công đều có bản cuối đọc được và mapping đã commit.

### Nhiệm vụ 6 — Phiên bản, baseline và sửa đổi bên ngoài

**File:** `ConflictPolicy.cs`, `BackupPlanner.cs`, phần lưu lịch sử của catalog; test chính sách và tích hợp.

**Đầu vào/đầu ra:** Nhận mapping trước và trạng thái hiện tại; trả quyết định giữ bản, tạo phiên bản hoặc xung đột theo bảng mục 7.

- [ ] Viết test nguồn đổi/đích nguyên → phiên bản mới, bản cũ và mọi mapping cũ vẫn đọc được.
- [ ] Viết test đích bị sửa bên ngoài → conflict; timestamp nguồn mới hơn không làm mất conflict.
- [ ] Viết test nguồn mất file → đích giữ nguyên; nguồn đổi tên có cùng nội dung → tái sử dụng, thêm mapping mới.
- [ ] Cài đặt cập nhật con trỏ logic sau commit bằng giao dịch; không cập nhật ánh xạ trước khi file mới tồn tại.
- [ ] Chạy test với nhiều SourceRootId có cùng relative path để bảo đảm không gộp lịch sử nhầm nguồn.

**Nghiệm thu:** Chạy sao lưu nhiều lần không nhân đôi nội dung đã có; không có đường ghi đè ngầm và không tự dọn phiên bản cũ.

### Nhiệm vụ 7 — Phục hồi sau gián đoạn và hủy

**File:** `RecoveryService.cs`, `CatalogRecoveryTests.cs`, phần xử lý lifecycle trong MainForm.

**Đầu vào/đầu ra:** Recovery đọc Operations/CleanupOperations và hiện trạng file; trả danh sách cần đối soát, không tự tiếp tục dọn nguồn.

- [ ] Chèn lỗi tại từng điểm bảng mục 11.4; chạy lại để kiểm tra trạng thái sau khởi động.
- [ ] Kiểm thử crash sau rename trước mapping commit: nhận lại đúng file hoặc báo mồ côi, không chép/xóa mù.
- [ ] Kiểm thử ổ đích đổi ký tự hoặc volume không khớp: yêu cầu chọn lại đúng kho; không ghi vào ổ thay thế.
- [ ] Kiểm thử đóng cửa sổ khi job đang chạy: yêu cầu hủy, chờ điểm dừng an toàn và lưu trạng thái; không chặn UI bằng Wait.
- [ ] Cài đặt màn hình báo công việc chưa hoàn tất và hành động kiểm tra/tiếp tục do người dùng chọn.

**Nghiệm thu:** Mọi điểm dừng đều giải thích được file nào còn nguồn, staging, đích hoặc quarantine; restart không kích hoạt dọn nguồn.

### Nhiệm vụ 8 — Restore qua manifest

**File:** `RestoreService.cs`, `RestoreTests.cs`, UI phục hồi tối thiểu.

**Đầu vào/đầu ra:** `RestoreAsync(...)` nhận manifest/phiên bản và restore root riêng; trả kết quả từng mapping.

- [ ] Viết test hai đường dẫn nguồn dùng chung nội dung → phục hồi đủ hai đường dẫn với bytes đúng.
- [ ] Viết test bản đích thiếu hoặc hash sai → không báo phục hồi thành công.
- [ ] Viết test traversal, reparse trong restore root và file nhận đã tồn tại → không thoát root, không ghi đè.
- [ ] Dùng cơ chế staging/verify/commit; giữ metadata đã hỗ trợ ở dạng tốt nhất và báo phần không giữ được.
- [ ] Chạy vòng khép kín fixture: sao lưu → đóng/mở ứng dụng dịch vụ → restore → so sánh toàn bộ đường dẫn và bytes.

**Nghiệm thu:** Có thể dựng lại cấu trúc nguồn khi các nội dung được tái sử dụng nằm rải rác ở cây đích khác tên.

### Nhiệm vụ 9 — Move vào quarantine với bằng chứng mới

**File:** `CleanupPolicy.cs`, `CleanupEligibility.cs`, `StableFileSession.cs`, `SourceQuarantineService.cs`, `SourceQuarantineTests.cs`, UI xác nhận.

**Đầu vào/đầu ra:** Policy chỉ đánh giá điều kiện; service lấy session ổn định, xác minh mới và đổi tên qua handle. Không có API xóa vĩnh viễn công khai.

- [ ] Viết test mặc định khóa, Backup mode khóa, scan thiếu khóa, manifest chưa bền vững khóa, xác nhận cũ khóa.
- [ ] Viết test chỉ mục cũ, bản đích mất/đổi bytes, nguồn bị thay ở cùng đường dẫn → nguồn hiện tại không bị dọn.
- [ ] Viết test same identity, cùng volume, ADS/EFS, hard link, reparse và thiếu quyền → Move bị chặn đúng lý do.
- [ ] Kiểm thử native trên Windows với nguồn/đích NTFS khác volume và fixture do test tự tạo: writer cạnh tranh không được chen vào phiên; rename/quarantine đúng identity.
- [ ] Kiểm thử đổi thư mục cha/alias trong thời điểm thao tác: hoặc ngăn được hoặc fail-closed, không đổi tên file ngoài phạm vi.
- [ ] Viết test hủy trước rename giữ nguyên nguồn; crash sau rename đối soát được bằng OperationId/identity.
- [ ] Viết test hoàn tác khi đường dẫn gốc bị chiếm → không ghi đè.
- [ ] Chỉ bật UI Move nếu tất cả kiểm thử an toàn bắt buộc có bằng chứng chạy thành công trên cấu hình hỗ trợ.

**Nghiệm thu:** Không có trường hợp “đọc hash rồi xóa theo path”; file rời nguồn phải còn bản đích đã xác minh và bản quarantine để hoàn tác. Không báo giải phóng dung lượng.

Nếu máy kiểm thử chỉ có một volume, vẫn chạy test policy và backup; test tích hợp hai volume được đánh dấu rõ là chưa chạy và Move tiếp tục bị khóa. Không tự tạo/mount/format ổ, không dùng thư mục dữ liệu thật để lấp chỗ trống kiểm thử.

### Nhiệm vụ 10 — Hoàn thiện UI, hiệu năng và đóng gói

**File:** MainForm và các form phụ thực sự cần thiết; README; hướng dẫn vận hành; cấu hình publish.

- [ ] Kiểm thử nút bấm theo trạng thái, kế hoạch hết hiệu lực và đóng ứng dụng khi đang chạy.
- [ ] Thử fixture tổng hợp khoảng 100.000 file, file dung lượng lớn và nhiều nội dung trùng; ghi cấu hình máy cùng thời gian/bộ nhớ, không hứa tốc độ cố định.
- [ ] Kiểm tra bảng ảo hóa/phân trang, tiến độ có giới hạn tần suất và hỗ trợ hủy trong các vòng đọc dài.
- [ ] Xuất báo cáo UTF-8; CSV phải escape đúng và vô hiệu hóa công thức khi ô bắt đầu bằng ký tự có thể được ứng dụng bảng tính diễn giải.
- [ ] Build Release, chạy toàn bộ test phù hợp Windows, kiểm thử vòng backup/restore và các kịch bản lỗi.
- [ ] Publish `win-x64` theo chế độ đã chọn, ghi rõ có cần .NET Desktop Runtime hay không; kiểm thử gói ở môi trường sạch.
- [ ] Ghi rõ các loại filesystem được hỗ trợ, ca chưa chạy, quy trình phục hồi và cách tìm manifest/quarantine.

**Nghiệm thu:** Người dùng có thể tự xem trước, sao lưu và phục hồi bằng hướng dẫn; mọi hạn chế của Move được hiển thị đúng, không chỉ nằm trong log.

## 16. Ma trận kiểm thử bắt buộc

| ID | Tình huống | Kết quả phải quan sát | Nhiệm vụ |
|---|---|---|---|
| T01 | Cùng bytes, khác toàn bộ nhánh thư mục | Không chép thêm, có mapping cho nguồn | 1, 3 |
| T02 | Khác tên/đuôi, cùng bytes | Nhận trùng nội dung | 3 |
| T03 | Cùng tên/size/time, khác bytes | Giữ hai nội dung | 1, 2, 6 |
| T04 | Hai nguồn mới cùng nội dung | Một bản mới, hai mappings; phụ thuộc an toàn | 3, 5 |
| T05 | Đích đã có nhiều bản trùng | Báo cáo; không xóa bản cũ | 3 |
| T06 | Nguồn bị sửa sau kế hoạch | Cần quét lại, không Move | 5, 9 |
| T07 | Ứng viên trùng bị xóa/hỏng | Không tin cache; giữ nguồn | 3, 5, 9 |
| T08 | Đích bị sửa ngoài ứng dụng | Conflict; không tự thay thế | 6 |
| T09 | Hết dung lượng/lỗi staging | Không commit thành công; nguồn nguyên | 5 |
| T10 | Rút ổ/đổi ký tự ổ | Dừng, kiểm tra đúng volume | 7 |
| T11 | Crash ở từng bước commit | Đối soát được; không tự dọn nguồn | 7 |
| T12 | Hủy giữa chép/xác minh | Không dọn file chưa đủ điều kiện | 5, 7, 9 |
| T13 | Root bằng nhau/lồng nhau/alias | Chặn | 2 |
| T14 | Junction/symlink/đổi cha | Không thoát ranh giới | 2, 8, 9 |
| T15 | Unicode, file rỗng, đường dẫn dài | Đúng bytes/tên hoặc lỗi rõ ràng | 2, 5 |
| T16 | Không đọc được một nhánh | Scan không đầy đủ, khóa thực thi/Move | 2, 3 |
| T17 | Same file identity/hard link | Không coi là bản sao độc lập để Move | 2, 9 |
| T18 | ADS/EFS/cloud placeholder | Báo giới hạn, không Move | 2, 9 |
| T19 | Manifest hỏng hoặc traversal | Từ chối an toàn | 4, 8 |
| T20 | Restore nội dung dùng chung | Khôi phục đủ mọi đường dẫn nguồn | 8 |
| T21 | Crash sau chuyển quarantine | Nhận đúng hiện trạng; hoàn tác được | 7, 9 |
| T22 | File mới chiếm đường dẫn gốc | Hoàn tác không ghi đè | 9 |
| T23 | Chạy lại cùng dữ liệu | Không tạo thêm nội dung trùng | 5, 6 |
| T24 | Hai ứng dụng ghi cùng kho | Một writer; bản còn lại bị từ chối rõ ràng | 4, 5 |
| T25 | Dry-run trên fixture | Nguồn/đích không có thay đổi cấu trúc hoặc bytes | 2 |

Những dòng chưa chạy phải báo “chưa chạy” cùng lý do, không được tính là pass. Test mock không thay thế chứng cứ native đối với hàng rào theo handle.

## 17. Tiêu chí bàn giao theo mốc

| Mốc | Được phép làm | Điều kiện qua mốc |
|---|---|---|
| A — Bộ khung | UI và dữ liệu mô phỏng | Build/test đạt, không có thực thi dữ liệu thật |
| B — Xem trước | Quét root do người dùng chọn | Chống trùng toàn cây đúng, báo quét thiếu đúng |
| C — Sao lưu | Thêm nội dung/phiên bản, giữ nguồn | Staging, verify, manifest và recovery đạt |
| D — Phục hồi | Restore sang root riêng | Đủ mọi đường dẫn và bytes theo manifest |
| E — Move an toàn | Chuyển từng nguồn vào quarantine | Kiểm thử native hai volume đạt và xác nhận mới |

Không nhảy từ mốc A sang Move chỉ để có nút hoạt động. Nếu hết thời gian ở một mốc, bàn giao đúng khả năng đã kiểm chứng và giữ phần chưa đạt ở trạng thái khóa.


