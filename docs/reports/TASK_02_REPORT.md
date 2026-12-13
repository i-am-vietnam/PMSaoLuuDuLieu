# Báo cáo Nhiệm vụ 2 — P2: Scanner, hash và PathGuard

## 1. Tóm tắt đã làm

Đã đọc lại `PROMPTS_CODEX_THEO_GIAI_DOAN.md`, toàn bộ P0/P2, `AGENTS.md`, tài liệu an toàn, báo cáo P1 và SPEC §6.1–6.2, §10, §14.1. Thực hiện riêng P2; chưa triển khai P3–P10. Không commit, branch, push, publish, tự mở UI hoặc chạy trên dữ liệu thật.

Core bổ sung bốn interface scanner/hasher/byte comparer/path guard, JobProgress, PathGuardResult; ScanResult có Warnings và FileSnapshot có MoveBlockReasons. Collection vẫn bất biến; Core không truy cập filesystem.

Infrastructure đã có:

- `WindowsPathGuard`: Path.GetFullPath, ranh giới dấu phân cách, final path từ handle, volume serial/file ID và identity ancestor để chặn root trùng/lồng/alias. Từ chối device path, reparse root/ancestor và thư mục case-sensitive; thiếu quyền/chứng cứ trả lỗi rõ.
- `DirectoryReadLease`: giữ handle thư mục từ volume đến root theo thứ tự trên xuống dưới, không chia sẻ ghi/xóa; giữ suốt scan và giải phóng khi hoàn tất/lỗi/hủy. Thư mục con cũng giữ handle khi duyệt để không bị thay bằng junction. Không phải dịch vụ Move của P9.
- `FileScanner`: liệt kê từng cấp bằng streaming, không ToList toàn cây trước; không theo reparse, ghi đường dẫn trong Errors/Exclusions/Warnings. Lỗi truy cập làm IsComplete=false. Lấy metadata/identity qua handle. Hard link/ADS/EFS có lý do không hỗ trợ Move. Offline/recall file không mở để hash; offline directory không duyệt. Không lưu ContentKey đọc dở khi lỗi/hủy.
- `.smartbackup` chỉ bị loại khi owner.json schema 1 hợp lệ. Marker được đọc dưới handle thư mục stable/nofollow. Thiếu/sai marker: quét như dữ liệu và cảnh báo. Marker bị khóa: ghi lỗi và vẫn quét các file người dùng đọc được bên cạnh. Không tạo kho hoặc marker.
- `Sha256ContentHasher`: IncrementalHash SHA-256, ArrayPool buffer 1 MiB, kiểm tra hủy giữa các lần đọc, trả ContentKey chỉ khi hoàn tất. `StreamingByteComparer`: hai buffer 64 KiB, xử lý short reads, độ dài còn lại khác thì trả false trước khi đọc.

UI có FolderBrowserDialog, Quét và xem trước bất đồng bộ, Hủy, tiến độ khoảng 10 Hz, số file/byte/lỗi/loại trừ/cảnh báo và trạng thái đầy đủ/không đầy đủ. Bảng file dùng VirtualMode để tránh tạo từng DataGridViewRow khi nạp kết quả lớn. Không quét lúc khởi động. Đóng khi quét yêu cầu hủy và chờ task dừng qua lifecycle async. Nút Sao lưu, Xác minh lại, Dọn nguồn và Move vẫn khóa. Ví dụ P1 vẫn có nhưng đường dẫn ví dụ không được đem quét; phải chọn lại root thật.

Hai yêu cầu thêm từ review P1 đã thực hiện: **xóa `src/SmartBackupMove.Infrastructure/Class1.cs`** sau khi có lớp thật; **chạy lại test toàn solution và xác nhận IntegrationTests net10.0-windows** bằng cả output và test metadata assembly. Review độc lập cuối không còn finding actionable trong phạm vi P2.

## 2. Danh sách file tạo mới / sửa

Đường dẫn tương đối với `SmartBackupMove/`.

Tạo mới:

```text
src/SmartBackupMove.Core/Abstractions/IFileScanner.cs
src/SmartBackupMove.Core/Abstractions/IContentHasher.cs
src/SmartBackupMove.Core/Abstractions/IByteComparer.cs
src/SmartBackupMove.Core/Abstractions/IPathGuard.cs
src/SmartBackupMove.Core/Models/JobProgress.cs
src/SmartBackupMove.Core/Models/PathGuardResult.cs
src/SmartBackupMove.Infrastructure/Windows/NativeMethods.cs
src/SmartBackupMove.Infrastructure/Windows/DirectoryReadLease.cs
src/SmartBackupMove.Infrastructure/FileSystem/WindowsPathGuard.cs
src/SmartBackupMove.Infrastructure/FileSystem/FileScanner.cs
src/SmartBackupMove.Infrastructure/FileSystem/Sha256ContentHasher.cs
src/SmartBackupMove.Infrastructure/FileSystem/StreamingByteComparer.cs
tests/SmartBackupMove.IntegrationTests/TestAssembly.cs
tests/SmartBackupMove.IntegrationTests/StreamingContentTests.cs
tests/SmartBackupMove.IntegrationTests/WindowsFixture.cs
tests/SmartBackupMove.IntegrationTests/WindowsPathGuardTests.cs
tests/SmartBackupMove.IntegrationTests/FileScannerTests.cs
tests/SmartBackupMove.IntegrationTests/CaseSensitiveTests.cs
tests/SmartBackupMove.IntegrationTests/DirectoryReadLeaseTests.cs
docs/P2_PLAN_VI.md
docs/reports/TASK_02_REPORT.md
docs/reports/P2_RED_STREAM_PATH.log
docs/reports/P2_RED_SCANNER.log
docs/reports/P2_RED_MARKER.log
docs/reports/P2_RED_OFFLINE_DIRECTORY.log
docs/reports/P2_RED_LOCKED_MARKER.log
docs/reports/P2_RED_DIRECTORY_LEASE.log
docs/reports/P2_RED_ANCESTOR.log
docs/reports/P2_GREEN_IO.log
docs/reports/P2_BUILD.log
docs/reports/P2_TEST.log
docs/reports/P2_SAFETY_REVIEW.json
docs/reports/TestResults/P2_*.trx
```

Sửa:

```text
src/SmartBackupMove.Core/Models/ScanResult.cs
src/SmartBackupMove.Core/Models/FileSnapshot.cs
src/SmartBackupMove.Infrastructure/SmartBackupMove.Infrastructure.csproj
src/SmartBackupMove.WinForms/MainForm.cs
src/SmartBackupMove.WinForms/MainForm.Designer.cs
tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj
README.md
```

Xóa: `src/SmartBackupMove.Infrastructure/Class1.cs` (placeholder P1). Không sửa planner/policy P1, báo cáo P1, hai tài liệu gốc hoặc dữ liệu người dùng. `.csproj` chỉ thêm reference Infrastructure cho IntegrationTests và InternalsVisibleTo để kiểm thử lease nội bộ; không thêm NuGet dependency.

## 3. Lệnh đã chạy và kết quả thực tế

Môi trường: Windows x64, .NET SDK **10.0.401**, adapter xUnit/VSTest từ template P1. Test có I/O chỉ dùng thư mục temp GUID do TemporaryWorkspace tạo và có marker sở hữu.

| Lệnh / bước | Kết quả thực tế |
|---|---|
| `dotnet --list-sdks` | Có 10.0.401 |
| `git status --short` tại thư mục cha | Báo không phải Git repository; không chạy lệnh Git ghi thay đổi |
| `dotnet test ...IntegrationTests.csproj` đầu | Restore lỗi NU1900 do sandbox không truy cập được NuGet; chưa chạy test, không tính RED |
| `dotnet restore SmartBackupMove.sln` với quyền mạng | Thành công, giữ nguyên audit/warnings-as-errors |
| RED stream/path, `dotnet test ...IntegrationTests.csproj --no-restore --logger 'console;verbosity=normal'` | **18 tổng: 5 pass, 11 fail, 2 skip**. Fail hành vi stub. Hai skip ban đầu do quoting cmd/mklink của harness, không phải môi trường không hỗ trợ; đã sửa và cuối cùng chạy thật |
| RED scanner cùng lệnh | **29 tổng: 17 pass, 12 fail, 0 skip**. Có 11 hành vi scanner chưa có và một lỗi sandbox đọc metadata ancestor. Một lần build CS1529 do using sai vị trí đã sửa trước lần RED này; không tính lỗi build làm test hành vi |
| I/O chạy trong tiến trình Windows ngoài sandbox | Ban đầu **28 pass, 1 fail** ở phục hồi ACL fixture; sau sửa, **31 pass, 0 fail, 0 skip**. Không thay đổi chương trình để bỏ kiểm tra an toàn cho vừa sandbox |
| Regression marker sai kiểu schema | RED **1 pass, 1 fail**, sửa kiểm ValueKind trước TryGetInt32 |
| Regression offline directory | RED **0 pass, 1 fail**, sửa chặn trước marker/liệt kê |
| Regression locked marker từ review | RED **0 pass, 1 fail**, sửa bắt lỗi marker cục bộ, tiếp tục quét siblings |
| Contract DirectoryReadLease | RED **0 pass, 1 fail** vì stub không giữ handle; triển khai lease và chạy GREEN native |
| `AncestorReplacement_CannotRedirectScanOutsideSelectedRoot` trước lease | **Pass** do NTFS đã chặn lúc leaf đang mở; log mang tên P2_RED_ANCESTOR.log nhưng **không tính là bằng chứng RED** cho cửa sổ trước khi mở root |
| `dotnet test SmartBackupMove.sln --no-restore --logger 'console;verbosity=normal' --logger 'trx;LogFilePrefix=P2' --results-directory docs/reports/TestResults` cuối | **91 tổng: 91 pass, 0 fail, 0 skip**: Core 55, Integration 36 |
| `dotnet build SmartBackupMove.sln -c Debug --no-restore` cuối | **Thành công, 0 warning, 0 error** |

Output tóm tắt thực tế:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)

SmartBackupMove.Core.Tests.dll
Test Run Successful.
Total tests: 55
     Passed: 55

...\bin\Debug\net10.0-windows\SmartBackupMove.IntegrationTests.dll
Test Run Successful.
Total tests: 36
     Passed: 36
```

VSTest in runtime framework `.NETCoreApp,Version=v10.0`; dòng runtime này không bao gồm platform suffix. Đã xác nhận riêng bằng:

```powershell
dotnet msbuild tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj -getProperty:TargetFramework,TargetPlatformIdentifier,TargetPlatformVersion
```

```json
{
  "TargetFramework": "net10.0-windows",
  "TargetPlatformIdentifier": "Windows",
  "TargetPlatformVersion": "7.0"
}
```

`IntegrationAssembly_TargetsNet10Windows` cũng đã pass: TargetFrameworkAttribute là `.NETCoreApp,Version=v10.0` và TargetPlatformAttribute bắt đầu bằng `Windows`. PlatformVersion 7.0 là target tối thiểu mặc định của TFM, không phải kết luận hệ điều hành máy test là Windows 7.

Log test cuối: `P2_TEST.log`. Hai TRX cuối là `TestResults/P2_net10.0_20261212190429.trx` (Core 55) và `TestResults/P2_net10.0_20261212190431.trx` (Integration 36); counters đều failed=0, notExecuted=0. Một lần chạy TRX trước dùng tên cố định bị hai project ghi chung, đã đổi sang LogFilePrefix; không dùng file ghi chung đó làm chứng cứ tổng cuối.

Test file **209.715.200 bytes (200 MiB)** đã chạy thật: ContentKey đúng expected streaming hash; managed heap tăng đo được **65.664 bytes**, dưới **52.428.800 bytes (50 MiB)**. Số đo là chênh lệch heap quản lý so baseline ở lần chạy này; ArrayPool có thể đã ấm, không phải tổng working set hoặc cam kết mọi máy. Test tắt parallel trong IntegrationTests để tránh nhiễu đo.

ACL test dùng deny ListDirectory trên thư mục con tự tạo, luôn khôi phục access descriptor trong finally. Lần đầu object ACL gốc chưa được đánh dấu thay đổi khiến SetAccessControl không phục hồi như mong đợi; đã sửa tạo DirectorySecurity và SetSecurityDescriptorBinaryForm. Hai fixture từ lần chạy lỗi được xác nhận GUID, absolute path dưới temp, marker trùng token và không reparse trước khi khôi phục ACL/dọn. Không còn fixture lỗi được bỏ mặc.

Đã rà `src/` bằng rg, bỏ bin/obj: không có File.Delete/Directory.Delete, File.Copy/Move, overwrite=true, FileMode.Create, ReadAllBytes, `.Wait()` hoặc `.Result`. Core không có File/Directory I/O. Native CreateFile chỉ dùng OPEN_EXISTING và quyền đọc/metadata. Các thao tác tạo/xóa/đổi tên/ACL/junction/fsutil chỉ nằm trong harness fixture. Metadata của ancestor được đọc để kiểm tra ranh giới; không liệt kê hoặc hash dữ liệu bên ngoài fixture trong các test. Kết quả lưu `P2_SAFETY_REVIEW.json`.

## 4. Bảng các ca kiểm thử SPEC §16 liên quan nhiệm vụ này

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T03 | `SameSizeAndTimeDifferentBytes_HaveDifferentContentKeys` | **Đạt**, hai file fixture cùng size/time khác bytes có ContentKey khác; test Core P1 cũng chạy lại và đạt |
| T13 | `SameRoot_IsRejected`; `NestedRoots_AreRejected` (hai chiều); `PrefixSibling_IsNotChild`; `JunctionAlias_OfDestination_IsRejected`; `NestedRootThroughJunctionAlias_IsRejected` | **Đạt, native Windows thật**, gồm alias junction và ranh giới prefix |
| T14 | `Junction_IsNotFollowed`; `AncestorReplacement_CannotRedirectScanOutsideSelectedRoot`; `DirectoryLease_BlocksAncestorReplacementUntilDisposed` | **Đạt** cho junction/no-follow và giữ ancestor trong scanner P2. Không thay thế chứng nhận rename qua handle của P9 |
| T15 | `UnicodeFile_PreservesNameHashAndIdentity`; `EmptyFile_HasKnownContentKey` | **Đạt** cho Unicode và file rỗng; đường dẫn dài >260 của quy trình backup thuộc P5, chưa nghiệm thu trong P2 |
| T16 | `UnreadableBranch_MakesScanIncomplete`; `LockedFile_ReportsClearError`; `LockedOwnerMarker_DoesNotHideReadableUserFiles` | **Đạt** với ACL deny thật, sharing violation thật, lỗi có đường dẫn và IsComplete=false |
| T17 | `HardLink_IsMarkedNotSupportedForMove` | **Đạt**, CreateHardLink trên fixture NTFS thật, cùng FileId và cả hai SupportedForMove=false. Không thực hiện Move |
| T18 | `AlternateDataStream_IsMarkedNotSupportedForMove`; `OfflineFile_IsNeverOpenedForHash`; `OfflineDirectory_IsNotTraversed` | **Đạt** ADS thật và bit Offline trên fixture. EFS thật và cloud provider/recall thật **chưa chạy**, không tạo chứng chỉ EFS hoặc hydrate dữ liệu người dùng |
| T25 | `DryRunScan_DoesNotChangeTrees` | **Đạt**, chụp trước/sau đầy đủ directory path, file path, length, SHA-256 cho hai cây; không có thay đổi cấu trúc/bytes, không tạo .smartbackup |
| T12 (phần đọc P2) | `CancelDuringHash_ReturnsNoKey`; `ByteComparer_CanBeCancelled`; `ScanCancellation_PropagatesAndNeverReturnsCompleteResult` | **Đạt** cho hủy stream/scanner. Hủy copy/verify/Move end-to-end thuộc các giai đoạn sau, chưa chạy |
| Bổ sung P2 | `CaseSensitiveRoot_IsRejected`; các test marker; byte comparer short reads/length/mismatch; read failure; memory 200 MiB; assembly Windows | **Đạt**; case-sensitive bật/tắt thật bằng fsutil trong fixture, không Skip ở lần cuối |

Các kịch bản T01/T02/T04/T05 trên dữ liệu quét và kế hoạch thật để P3; các ca catalog/copy/recovery/restore/Move khác để P4–P9. Test giả được dùng đúng phạm vi: ControlledReadStream chèn hủy/lỗi/short reads, RejectReadHasher phát hiện gọi hash trên offline, callback hasher thử đổi ancestor. Mock không được tính là chứng cứ native Move. Tổng pass/fail/skip đếm từng ca Theory, không phải số phương thức test.

## 5. Những điểm lệch so với SPEC và lý do

- Thêm Warnings và MoveBlockReasons vào record sẵn có để giữ thông tin cảnh báo/giới hạn file đặc biệt, không bỏ trường tối thiểu §14.1. Chữ ký ScanAsync thêm progress tùy chọn sau CancellationToken, giữ cách gọi hai tham số.
- Scanner P2 hash mọi file thường đọc được ở cả hai root. Tối ưu chỉ hash đích có size phù hợp, byte verification ứng viên và planner thật thuộc P3; chưa thực hiện trước.
- Quy định marker rõ tên field `StoreId`, `SchemaVersion`, `CreatedUtc`, `MachineName`; chỉ chấp nhận schema 1, GUID khác rỗng, thời gian UTC và machine name không rỗng. P4 cần dùng cùng hợp đồng hoặc có migration rõ; chưa tạo marker thực tế.
- Với file/thư mục offline không đọc nội dung, scanner đặt IsComplete=false dù liệt kê metadata được; tránh trình bày là đã kiểm tra đầy đủ nội dung. Reparse thông thường được báo loại trừ, không duyệt.
- Giữ DirectoryReadLease trong P2 để không theo alias thay đổi trong khi đọc; chưa có StableFileSession/token/rename/quarantine của P9. InternalsVisibleTo chỉ phục vụ test lifetime của helper đang dùng thực tế.
- VirtualMode được dùng sớm trong bảng file P2 để nạp kết quả gọn, chưa có lập kế hoạch thật, bộ lọc/action hoặc xuất báo cáo của P3.
- Một số test Windows phải chạy ngoài sandbox vì sandbox từ chối metadata ancestor. Không tự nâng quyền trong ứng dụng, không sửa quyền trên dữ liệu thật, không bỏ kiểm tra khi thiếu quyền. Không thêm dependency.
- Chưa kiểm tra giao diện trực quan vì P0 cấm agent tự mở cửa sổ; build UI, code review điều phối async/closing và test service đã thực hiện. Không tuyên bố đã nghiệm thu thao tác UI thủ công.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau

- Người dùng tự mở UI để kiểm tra chọn thư mục, tiến độ/Hủy, đóng khi quét và bố cục/DPI. Agent chưa mở cửa sổ hoặc thử dữ liệu thật.
- Native tests đã chạy trên fixture NTFS cục bộ. EFS thật, cloud provider thật, mount point thật, mạng/exFAT/FAT32 chưa có chứng cứ P2. Khi không truy vấn được identity/case/streams hoặc không giữ được handle, chương trình báo lỗi/scan thiếu; không tự bỏ kiểm tra.
- UI P2 chỉ hiển thị scan; không đưa ra quyết định ReuseExisting đã xác minh trên dữ liệu thật. Hash một luồng chính không chứng minh đã bảo toàn ADS/EFS hoặc đủ điều kiện Move.
- Chưa có SQLite, catalog, journal, manifest, sao chép, recovery, restore, token xác minh hay thao tác Move. Các nút ghi/dọn nguồn tiếp tục khóa. Không có đường code xóa nguồn.
- Cần review/duyệt P2 theo quy trình dự án trước P3. Sau đó mới tối ưu hash đích theo kích thước, dựng plan thật, xác nhận ứng viên bằng bytes và báo cáo UTF-8.
- Tham chiếu native đã đối chiếu với nguồn Microsoft: [GetFileInformationByHandle](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfileinformationbyhandle), [BY_HANDLE_FILE_INFORMATION](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/ns-fileapi-by_handle_file_information), [FindFirstStreamW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-findfirststreamw), [GetFinalPathNameByHandleW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-getfinalpathnamebyhandlew), [CreateFileW](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-createfilew). Identity 64-bit này không được dùng làm chứng nhận Move trên ReFS; Move MVP chỉ dành cho NTFS đã kiểm thử.
