# Báo cáo nhiệm vụ 03 — Planner trên dữ liệu quét thật

Ngày: 12/12/2026. Phạm vi: P0/P3 và sửa review cloud P2 theo yêu cầu. P1/P2 đã được người dùng xác nhận review đạt. Không commit, branch, push, publish; không mở UI, không thao tác dữ liệu thật.

## 1. Tóm tắt đã làm.

### Sửa lỗi review P2 — placeholder cloud

- Viết test trước, chạy RED đúng lỗi: classifier cũ bỏ ReparsePoint trước cloud. `EntryClassifier` mới ưu tiên Offline (0x1000), RecallOnOpen (0x40000), RecallOnDataAccess (0x400000), áp dụng cả file/thư mục, có hoặc không ReparsePoint.
- Scanner kiểm thuộc tính cloud trước mở entry/đi xuống thư mục; không mở nội dung, hash hoặc hydrate mục đã nhận là placeholder. `CloudExclusions` bất biến tách riêng khỏi loại trừ thông thường, mỗi mục có `SupportedForMove=false`; lượt quét `IsComplete=false`, lý do được giữ trong `Exclusions`.
- Không dựng FileSnapshot giả khi chưa có identity/nội dung. Root cloud cũng được liệt kê ngay cả khi root kia không tồn tại. Giữ metadata thuộc tính và đường dẫn trong CloudPlaceholderExclusion.
- UI có dòng riêng, số lượng và cảnh báo **CHƯA ĐƯỢC SAO LƯU**. CSV/JSON giữ danh sách cloud; lọc hành động không giấu chẩn đoán cloud.
- Bổ sung sau review độc lập: ancestor/root chuyển Offline sau scan phải chặn đối chiếu, đọc 0 byte và ghi CloudExclusions vào đúng cây. DirectoryReadLease kiểm trước metadata rồi kiểm lại thuộc tính qua handle. Root inspection chạy worker, không I/O trên UI thread.

### P3 — Xem trước

- PlanningService nối scanner → xác nhận ứng viên → planner thuần. Chỉ hash file đích có Length thuộc tập file nguồn được chọn; các file đích khác vẫn được giữ metadata để tránh chiếm tên.
- Lookup ContentKey giữ nhiều location, thứ tự ordinal. So bytes bằng IByteComparer trên handle đọc ổn định, kiểm root identity và snapshot identity/length/time trước/sau đọc. Hash giả bằng nhau nhưng bytes khác không được reuse; mất/mismatch thì thử ứng viên kế hoặc dự kiến chép mới/giữ phiên bản.
- Hai nguồn trùng nội dung phải được đối chiếu trước ReusePlanned, có DependsOnActionId. `.smartbackup\staging` không làm ứng viên, kể cả marker quản lý chưa hợp lệ. Báo số bản đích trùng thêm đã được đối chiếu, không xóa bản nào.
- Action giữ VerificationState và danh sách CandidateChecks; plan giữ PlanId, digest request/root/filter/mode, scans và bằng chứng. Scan thiếu khóa thực thi. Ba số byte riêng: nội dung mới cần chép, bytes thực đọc từ cả hai stream đối chiếu, nội dung đã có ở đích.
- UI bảng thật VirtualMode, bộ lọc loại hành động và glob include; đổi root/filter/mode đánh plan hết hiệu lực, bảng mờ, phải quét lại. Hủy và đóng chờ task dừng. Sao lưu/Move/dọn nguồn tiếp tục khóa.
- Xuất CSV/JSON UTF-8 qua SaveFileDialog, chỉ CreateNew ngoài hai cây; escape CSV và vô hiệu tiền tố công thức. Giữ lease nguồn/đích/output, kiểm live root identity khớp scan và chặn alias. Thiếu identity hoặc root đã thay thì từ chối xuất.
- Xung đột với thư mục đích rỗng cũng được dành tên và đề xuất phiên bản. Không thêm dependency, catalog, journal, staging writer hoặc executor.

## 2. Danh sách file tạo mới / sửa (đường dẫn tương đối).

Tính từ thư mục `SmartBackupMove`:

| Trạng thái | File |
|---|---|
| Mới | `src/SmartBackupMove.Core/Models/CloudPlaceholderExclusion.cs` |
| Mới | `src/SmartBackupMove.Core/Models/PlanningEvidence.cs` |
| Mới | `src/SmartBackupMove.Core/Planning/ContentLocationPolicy.cs` |
| Mới | `src/SmartBackupMove.Core/Planning/PathFilter.cs` |
| Mới | `src/SmartBackupMove.Core/Planning/PlanText.cs` |
| Mới | `src/SmartBackupMove.Core/Planning/PlanViewState.cs` |
| Sửa | `src/SmartBackupMove.Core/Models/ScanResult.cs` |
| Sửa | `src/SmartBackupMove.Core/Models/PlannedFileAction.cs` |
| Sửa | `src/SmartBackupMove.Core/Models/BackupPlan.cs` |
| Sửa | `src/SmartBackupMove.Core/Planning/BackupPlanner.cs` |
| Mới | `src/SmartBackupMove.Infrastructure/FileSystem/EntryClassifier.cs` |
| Mới | `src/SmartBackupMove.Infrastructure/Windows/CloudPlaceholderException.cs` |
| Mới | `src/SmartBackupMove.Infrastructure/Planning/PlanningService.cs` |
| Mới | `src/SmartBackupMove.Infrastructure/Reporting/PlanReportExporter.cs` |
| Sửa | `src/SmartBackupMove.Infrastructure/FileSystem/FileScanner.cs` |
| Sửa | `src/SmartBackupMove.Infrastructure/Windows/DirectoryReadLease.cs` |
| Sửa | `src/SmartBackupMove.WinForms/MainForm.cs` |
| Sửa | `src/SmartBackupMove.WinForms/MainForm.Designer.cs` |
| Mới | `tests/SmartBackupMove.Core.Tests/PlanningEvidenceTests.cs` |
| Mới | `tests/SmartBackupMove.Core.Tests/PathFilterTests.cs` |
| Sửa | `tests/SmartBackupMove.Core.Tests/TestData.cs` |
| Sửa | `tests/SmartBackupMove.Core.Tests/BackupPlannerTests.cs` |
| Mới | `tests/SmartBackupMove.IntegrationTests/CloudPlaceholderTests.cs` |
| Mới | `tests/SmartBackupMove.IntegrationTests/PlanningServiceTests.cs` |
| Mới | `tests/SmartBackupMove.IntegrationTests/PlanReportExporterTests.cs` |
| Sửa | `tests/SmartBackupMove.IntegrationTests/FileScannerTests.cs` |
| Sửa | `README.md` |
| Mới | `docs/P3_PLAN_VI.md`, `docs/reports/TASK_03_REPORT.md` |
| Mới | `docs/reports/P3_*.log`, `docs/reports/P3_SAFETY_REVIEW.json`, `docs/reports/TestResults/P3/*.trx`, `docs/reports/TestResults/P3_Final/*.trx` |

`Infrastructure/Class1.cs` đã được xóa ở P2; kiểm tra P3 xác nhận vẫn không tồn tại. Không sửa csproj/dependency. Fixture Core cũ nay cung cấp bằng chứng bytes mô phỏng tường minh; test tính xác định so dữ liệu action serialize thay vì equality của backing array ImmutableArray lồng nhau, không bỏ assertion hành vi.

## 3. Lệnh đã chạy và kết quả THỰC TẾ.

Các lệnh dưới chạy tại thư mục SmartBackupMove, SDK 10.0.401. Native test cần chạy ngoài sandbox hạn chế metadata thư mục cha; mọi file/thư mục thao tác bởi test đều thuộc TemporaryWorkspace tự tạo có marker. ACL/attributes/junction được khôi phục và fixture kiểm marker trước dọn.

### TDD và hồi quy

| Log | Lệnh/nhóm lọc đã chạy | Kết quả thực tế lúc chạy |
|---|---|---|
| `P3_RED_CLOUD.log` | `dotnet test tests/SmartBackupMove.IntegrationTests --filter FullyQualifiedName~CloudPlaceholderTests` | 13 test: 6 pass, 7 fail, 0 skip; sai thứ tự ưu tiên cloud/reparse |
| `P3_GREEN_CLOUD.log` | CloudPlaceholderTests và các test Offline cũ | 15 pass, 0 fail/skip sau sửa cloud |
| `P3_RED_PLANNING.log` | PlanningEvidenceTests và PlanningServiceTests đầu tiên | Core 4 fail; Integration 11 fail đúng hành vi chưa có planning/verification |
| `P3_RED_FILTER.log` | PathFilterTests | 3 pass, 2 fail đúng glob chưa xử lý |
| `P3_RED_REPORT.log` | PlanReportExporterTests đầu tiên | 10 fail đúng exporter chưa có hành vi |
| `P3_GREEN_PLANNING.log` | Suite giữa quá trình | Core 63 pass/1 fail; Integration 60 pass. Tên log không phải chứng nhận đạt: assertion equality backing array cần sửa như mục 2 |
| `P3_GREEN_SERVICE_REPORT.log` | `dotnet test SmartBackupMove.sln` | Core 64 pass; Integration 70 pass; 0 fail/skip |
| `P3_RED_DIRECTORY_TARGET.log` | thư mục đích rỗng/dry-run/filter | 2 pass, 1 fail: chưa dành tên thư mục rỗng |
| `P3_TEST_PRE_REVIEW.log` | toàn solution trước review | Core 64 + Integration 73 pass, 0 fail/skip |
| `P3_RED_CLOUD_ROOT.log` | CloudRoot_RemainsVisibleEvenWhenOtherRootCannotBeScanned | 1 fail: root cloud bị guard giấu trước scanner |
| `P3_RED_REVIEW.log` | ParentBecomesOfflineAfterScan và MissingRootIdentity | 3 fail: vẫn đọc 6 bytes hoặc exporter không từ chối |
| `P3_GREEN_REVIEW.log` | nhóm trên và CloudRoot | 4 pass, 0 fail/skip |
| `P3_RED_ROOT_CHANGE.log` | ParentBecomesOfflineAfterScan mở rộng rootChanged và RootReplacedAfterScan | 2 pass, 3 fail: thiếu cloud riêng khi root đổi, chưa chặn root identity cũ |

Không lấy lỗi compile làm RED. Test biến thể junction thay root bổ sung kiểm chứng cùng hàng rào identity/lease sau RED root replacement. Tất cả test hiện tại đều nằm trong suite cuối bên dưới.

### Build và test cuối

```text
dotnet build SmartBackupMove.sln -c Debug
Build succeeded.
    0 Warning(s)
    0 Error(s)

dotnet test SmartBackupMove.sln --logger "console;verbosity=minimal" --logger trx --results-directory docs/reports/TestResults/P3_Final
Passed! - Failed: 0, Passed: 64, Skipped: 0, Total: 64 - SmartBackupMove.Core.Tests.dll
Passed! - Failed: 0, Passed: 81, Skipped: 0, Total: 81 - SmartBackupMove.IntegrationTests.dll
```

Tổng: **145 pass, 0 fail, 0 skip**. Log đầy đủ: `P3_BUILD.log`, `P3_TEST.log`; hai TRX cuối nằm trong `TestResults/P3_Final`. Các ca native ACL, hard link, ADS, junction và case-sensitive đều chạy, không skip trên máy này.

Xác nhận TFM thực tế, không suy từ nhãn console `(net10.0)`:

```text
dotnet msbuild tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj -getProperty:TargetFramework,TargetPlatformIdentifier,TargetPlatformVersion
TargetFramework: net10.0-windows
TargetPlatformIdentifier: Windows
TargetPlatformVersion: 7.0
```

`TestAssembly.IntegrationAssembly_TargetsNet10Windows` cũng pass, kiểm assembly TargetFrameworkAttribute `.NETCoreApp,Version=v10.0` và TargetPlatformAttribute Windows. Log build/test chỉ rõ đường dẫn DLL `bin/Debug/net10.0-windows`; log property giữ tại `P3_TARGET_FRAMEWORK.log`.

Rà `rg` lưu `P3_SAFETY_REVIEW.json`: product không có File.Delete/Move/Copy, Directory.Delete/Move; không ReadAllBytes/ReadAllText/ReadAllLines; không `.Wait()`/`.Result` trong UI; Core không File/Directory/FileStream I/O. Chỉ có write mode `FileMode.CreateNew` + `FileAccess.Write` ở exporter bên ngoài hai cây. StartsWith kiểm containment có separator boundary; các vị trí khác chỉ xử lý device prefix hoặc tên thiết bị dành riêng. `Class1.cs` không tồn tại.

Review độc lập chỉ đọc đã đóng các finding cloud ancestor, UI root I/O và exporter missing/stale identity sau sửa. Reviewer không tự chạy UI. `git status --short` cho biết thư mục chưa là Git repository; không tạo repo hoặc thay đổi Git.

## 4. Bảng các ca kiểm thử SPEC §16 (T01..T25) liên quan nhiệm vụ này.

Các hàng đạt là phạm vi xem trước/P3 và hồi quy P1/P2; không tuyên bố mapping bền vững hoặc executor đã có.

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T01 | `BaiTapDifferentTrees_ReusesBytesVerifiedExistingFile` | Đạt fixture ThuMucUSB2/Đã học/BaiTap.pdf → Ổ D/MucRon/Đã học/BaiTap.pdf; ReuseExisting, 0 byte mới, 6 byte đối chiếu, 3 byte sẵn có. Mapping bền vững để P4/P5 |
| T02 | `DifferentNameAndExtension_ReusesExisting` | Đạt |
| T03 | `HashEqualButBytesDifferent_IsNotReused`, `SameSizeAndTimeDifferentBytes_HaveDifferentContentKeys`, `SamePathDifferentContent_KeepsBoth` | Đạt planner/hash; fake hash không đánh lừa comparer |
| T04 | `TwoNewSourcesSameBytes_HaveOneVerifiedPrimary`, `HashCollisionBetweenSources_DoesNotSharePrimary` | Đạt 1 primary + dependency khi bytes bằng; khác bytes có 2 primary. Ghi mappings để P5 |
| T05 | `DuplicateDestinations_ChoosesOrdinalAndReportsExtraCopies` | Đạt chọn ordinal, báo bản thêm, không xóa |
| T06 | `RootReplacedAfterScan_RejectsExport` | Đạt phần root identity/export; nguồn bị sửa trước thực thi/Move chưa chạy, thuộc P5/P9 |
| T07 | `MissingCandidate_DoesNotAuthorizeCleanup`, `MismatchCandidate_TriesNextCandidate`, `StagingFile_IsNeverReuseTarget` | Đạt không tin ứng viên mất/hỏng/staging; cleanup mặc định khóa |
| T08 | — | Chưa chạy: baseline đích sửa ngoài thuộc P6 |
| T09 | — | Chưa chạy: staging writer/hết dung lượng thuộc P5 |
| T10 | — | Chưa chạy: rút ổ/đổi ký tự ổ thuộc P7 |
| T11 | — | Chưa chạy: crash commit thuộc P7 |
| T12 | `ByteComparer_CanBeCancelled`, `ScanCancellation_PropagatesAndNeverReturnsCompleteResult` | Đạt hủy đọc/scan; hủy chép/quarantine chưa chạy, thuộc P5/P7/P9 |
| T13 | `SameRoot_IsRejected`, `NestedRoots_AreRejected`, `PrefixSibling_IsNotChild`, `JunctionAlias_OfDestination_IsRejected`, `ExportInsideEitherRoot_IsRejected` | Đạt |
| T14 | `Junction_IsNotFollowed`, `AncestorReplacement_CannotRedirectScanOutsideSelectedRoot`, `RootReplacedByJunction_RejectsExportThroughRealPath`, `ExportThroughJunctionAlias_IsRejected` | Đạt native junction/cha và ranh giới báo cáo; không tuyên bố symlink/mount point thật đã thử |
| T15 | `UnicodeFile_PreservesNameHashAndIdentity`, `EmptyFile_HasKnownContentKey`, `JsonAndCsvExport_AreUtf8AndRetainCloudExclusions` | Đạt Unicode/rỗng/UTF-8; đường dẫn dài đầy đủ chưa chạy riêng |
| T16 | `IncompleteScan_BlocksExecution`, `UnreadableBranch_MakesScanIncomplete` | Đạt lỗi ACL làm scan thiếu, plan khóa |
| T17 | `HardLink_IsMarkedNotSupportedForMove` | Đạt native hard link; Move vẫn khóa |
| T18 | `AlternateDataStream_IsMarkedNotSupportedForMove`, `CloudFlags_TakePriorityOverReparse_ForFilesAndDirectories`, `OfflineEntry_HasSeparateCloudExclusionAndIncompleteScan`, `ParentBecomesOfflineAfterScan_DoesNotReadBytes`, `CloudRoot_RemainsVisibleEvenWhenOtherRootCannotBeScanned` | Đạt ADS và cloud giả lập thuộc tính; cloud+reparse được test classifier cho file/thư mục, không thử provider/EFS thật |
| T19 | — | Chưa chạy: manifest/traversal restore thuộc P4/P8 |
| T20 | — | Chưa chạy: restore thuộc P8 |
| T21 | — | Chưa chạy: recovery/quarantine thuộc P7/P9 |
| T22 | — | Chưa chạy: hoàn tác quarantine thuộc P9 |
| T23 | — | Chưa chạy: chạy lại backup thực thuộc P5/P6 |
| T24 | — | Chưa chạy: writer lock catalog thuộc P4/P5 |
| T25 | `ScannerToPlanner_DryRunLeavesBothTreesUnchanged`, `DryRunScan_DoesNotChangeTrees` | Đạt so path/thư mục/length/SHA-256 trước và sau; không tạo file/thư mục trong hai cây |

Test bổ sung đạt: `DestinationLengthsNotInSource_AreNotHashed`, `IncludeFilter_LimitsActionsAndDestinationHashLengths`, `ExistingEmptyDirectory_KeepsBothWithVersionedFileName`, `ChangingRoot_InvalidatesPlan`, `ChangingFilterOrMode_InvalidatesPlan`, `CsvCell_EscapesAndNeutralizesFormulas`, `MissingRootIdentity_RejectsExportBeforeCreatingFile`, `ExportNeverOverwritesExistingFile`; giữ test hash 200 MiB với tăng managed memory <50 MiB.

## 5. Những điểm lệch so với SPEC và lý do.

- Cloud chưa có identity/bytes được biểu diễn bằng CloudPlaceholderExclusion thay vì FileSnapshot giả; vẫn SupportedForMove=false, Exclusions rõ và scan thiếu. Tránh phát sinh hash/identity không có chứng cứ.
- Planner nhận thêm PlanningEvidence tùy chọn. Không truyền bằng chứng thì không tự công nhận reuse dù ContentKey bằng nhau, để tuân thủ P0 yêu cầu bytes. Record VerificationState và CandidateChecks là dữ liệu xem trước, không token quyền Move.
- Bổ sung Directories vào ScanResult để không đề xuất chép file vào tên đã bị thư mục rỗng chiếm. Đây là metadata chỉ đọc cần cho tính đúng của kế hoạch P3.
- Glob include được quy định cụ thể trong README vì SPEC chưa chốt cú pháp. Hash nguồn vẫn đọc toàn cây để giữ báo cáo đầy đủ; hash đích dựa tập length của nguồn được chọn. Lỗi/cloud ngoài filter vẫn khóa plan.
- UI mẫu P1 được thay bằng kế hoạch thật theo P3. Không tự mở UI để kiểm tra trực quan, tuân thủ P0. VirtualMode đã nối trong code nhưng benchmark 100k dòng để P10.
- Kế hoạch lỗi thiếu root identity hoặc root đổi không được xuất file, vì không đủ chứng cứ nơi lưu nằm ngoài cả hai cây qua mọi alias; UI vẫn hiển thị lỗi để người dùng chọn root hợp lệ/quét lại. Kế hoạch thiếu nội dung nhưng đủ identity và root không đổi vẫn có thể xuất chẩn đoán.
- Không có catalog nên chưa ưu tiên location “đã quản lý và hợp lệ”; sử dụng ordinal như P3 cho phép. Báo số bản trùng thêm trong các nhóm nội dung nguồn đã đối chiếu; không quét so bytes toàn bộ các nhóm đích không liên quan nguồn.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau.

- Chưa thử provider OneDrive thật hoặc đo việc hydrate thực tế: đã test classifier 12 tổ hợp thuộc tính và fixture Offline trên file/thư mục/root, kiểm không gọi hash/đọc bytes. Không suy kết quả này thành kiểm thử mọi cloud provider.
- EFS thật, mount point, UNC/SUBST thật và đường dẫn dài đầy đủ chưa được kiểm thử riêng. Hàng rào export fail closed khi thiếu/đổi root identity đã có hồi quy; alias junction đã chạy native. Lỗi quyền hoặc filesystem không hỗ trợ trả lỗi/khóa, không coi thành công.
- UI chưa được mở bằng agent theo P0; người dùng tự kiểm bố cục, FolderBrowserDialog/SaveFileDialog, bộ lọc, bảng mờ và hủy. Logic invalidation có unit test, WinForms đã build thành công.
- Plan có thể cũ ngay sau khi các handle đọc được đóng. Kết quả BytesEqual chỉ mô tả phiên xem trước, không bảo đảm tương lai và không cấp quyền dọn nguồn. P5/P9 phải xác minh mới trên phiên handle ổn định.
- Bộ đếm byte đã có là logical bytes tương ứng action ReuseExisting; không phải dung lượng ổ giải phóng. Mỗi nguồn là một action; số liệu không trình bày thành “tiết kiệm” cộng gộp.
- Hủy/lỗi xuất có thể để file báo cáo dở bên ngoài hai cây. CreateNew không ghi đè; chọn tên mới khi thử lại, không tự xóa file.
- P4 mới làm SQLite/catalog/journal/manifest; P5–P7 mới ghi sao lưu/recovery; P8 restore; P9 Move sau các mốc an toàn; P10 hiệu năng 100k file/hoàn thiện UI. Chưa làm các nhiệm vụ này, Move và toàn bộ nút thực thi vẫn khóa.
