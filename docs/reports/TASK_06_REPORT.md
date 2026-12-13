# Báo cáo Nhiệm vụ 6 — Baseline, phiên bản và sửa đổi bên ngoài

## 1. Tóm tắt đã làm

Thực hiện P0/P6, SPEC §7.1–7.2 và sửa review P5. P1–P5 được người dùng xác nhận review đạt. Không commit/branch/push/publish, không mở UI hoặc thao tác dữ liệu người dùng; I/O test chỉ trong TemporaryWorkspace tự tạo có marker, cleanup kiểm absolute boundary. Không thêm dependency. Dùng catalog/journal/ManifestStore hiện có; owner.json giữ nguyên hợp đồng P2/P4.

**Baseline và lịch sử:** BaselineHistory chọn mapping từ job BackupVerified có ManifestDurable=1 theo đúng SourceRootId và SourceRelativePath (OrdinalIgnoreCase). CatalogSequence đọc từ Jobs.rowid, không dùng thời gian hệ thống để chọn job mới nhất. Vì executor một writer, thứ tự job trong catalog dùng được cho luồng hiện tại; test đồng hồ lùi bảo đảm không chọn lại baseline cũ. Hai root khác identity có lịch sử riêng dù tên tương đối giống nhau.

ConflictPolicy.Evaluate thể hiện bảy dòng SPEC §7.1, có chín ca bảng quyết định cho các biến thể:

| Baseline / nguồn / đích | Quyết định |
|---|---|
| Chưa có baseline, có ứng viên đã so bytes | ReuseExisting. |
| Chưa có baseline, nội dung mới | CopyNew; planner xử lý tên bị chiếm bằng KeepBothVersion. |
| Nguồn bằng baseline, đích bằng baseline | Unchanged; thực thi vẫn kiểm bytes trước mapping, không chép thêm. |
| Nguồn khác baseline, đích còn nguyên | CreateVersion; giữ bản cũ hoặc dùng bản đúng nội dung đã có rồi thêm mapping liên kết. |
| Đích bị sửa, nguồn đổi hoặc không đổi | Conflict, giữ tất cả, không tự giải quyết theo timestamp. |
| Nguồn mất, đích còn | KeepHistory, không mirror/xóa. |
| Không đủ chứng cứ, đích thiếu/không xác minh được | Blocked/NeedsRescan, giữ nguồn. |

PlanningService đọc catalog chỉ đọc; kiểm identity/hash của bản baseline bằng handle ổn định, kể cả khi độ dài cũ không còn nằm trong nhóm độ dài nguồn được quét. BaselineEvidence và PreviousMappingId đi vào plan và PlanDigest. Conflict được xét trước dedup/version. Xem trước hiển thị location cần xem xét trong plan, không sửa catalog.

Executor kiểm baseline hiện hành trước mở session ghi và lần nữa trong writer.lock. Plan lỗi thời trả NeedsRescan trước tạo job/copy. Khi chạy từng file, mở lại baseline bằng handle không share Write/Delete, hash thật và giữ đến hết mapping transaction. Đích đổi sau preview -> operation/job Conflict, location Invalid, không thêm mapping. File cuối mới chỉ có mapping khi transaction location/mapping/journal thành công; PreviousMappingId phải trỏ mapping hiện hành cùng root/path, được kiểm trong chính transaction. Lỗi transaction giữ mapping cũ; không viết lại bytes hoặc mapping đã có. Manifest cũ vẫn đọc và trỏ đúng bản cũ.

Nguồn đổi tên cùng nội dung thêm mapping đường dẫn mới, có thể dùng chung location; không gắn PreviousMappingId từ tên khác. Nguồn mất file giữ location/mapping cũ. Ba lượt không đổi không thêm nội dung, nhưng có các mapping mới nối chuỗi kiểm tra/lịch sử.

**Sửa riêng review P5 — exception ngoài whitelist:** Đã viết test RED trước sửa. Catch Exception ở executor nằm trong scope session đang còn sống, ghi lại operation hiện hành và job trước khi trả kết quả; khi chưa có side effect dữ liệu thì Failed, khi đã qua intent/staging/rename/mapping thì NeedsRecovery. Thông báo chứa loại exception và lỗi cụ thể. SafeCopyService chỉ xử lý lỗi I/O/hủy/SQLite dự kiến; ObjectDisposedException và lỗi lập trình được đưa ra executor, không bị coi là lỗi copy thông thường. Catch finalization cũng không giới hạn whitelist. Không báo job hoàn tất; lỗi ghi operation/job được cộng vào thông báo. Mappings đã commit được giữ cho đối soát, không xóa để rollback.

Năm ca kiểm chứng Crypto/ObjectDisposed gồm trước staging, tạo staging rồi ném lỗi, ObjectDisposed sau staging, rename thật rồi ném lỗi và callback sau MappingCommitted. Các ca xác nhận operation/job persisted khi mở lại catalog, ManifestDurable=0, nguồn không đổi.

**Dry-run và UI:** Xem trước không tạo .smartbackup, writer.lock, WAL/SHM hoặc migration. Test đã phát hiện ReadOnly SQLite đơn thuần vẫn tạo sidecars; đã sửa bằng immutable URI + ReadOnly/query_only với DB/sidecar handles giữ ổn định và reader trên writer.lock sẵn có. Từ chối kho có writer bận hoặc WAL/journal còn dữ liệu, không âm thầm bỏ qua WAL. UI báo “Đích đã bị sửa bên ngoài — cần quyết định”, khóa Sao lưu nếu Conflict, không có nút tự giải quyết. Giữ xác nhận Yes mới mở phiên ghi và await using/DisposeAsync; Move/Dọn nguồn vẫn khóa.

Review độc lập bằng requesting-code-review đọc P0/P6, SPEC và code/tests, không phát hiện Critical/Important đã xác nhận. Reviewer chỉ đọc, không chạy suite/UI; số liệu dưới đây do phiên chính chạy thật.

## 2. Danh sách file tạo mới / sửa (đường dẫn tương đối)

Đường dẫn tương đối với SmartBackupMove:

| Loại | File | Nội dung |
|---|---|---|
| Tạo | src/SmartBackupMove.Core/Models/BaselineEvidence.cs | Evidence baseline và VersionDecision. |
| Tạo | src/SmartBackupMove.Core/Planning/BaselineHistory.cs | Chọn baseline hoàn tất theo root/path/thứ tự catalog. |
| Tạo | src/SmartBackupMove.Infrastructure/Backup/BaselineFileSession.cs | Phiên handle ổn định và hash bản đích baseline. |
| Tạo | tests/SmartBackupMove.Core.Tests/BaselinePolicyTests.cs | 11 ca bảng quyết định, history và digest. |
| Tạo | tests/SmartBackupMove.IntegrationTests/BaselineBackupTests.cs | 7 ca version, external edit, roots, đổi tên và clock rollback. |
| Tạo | tests/SmartBackupMove.IntegrationTests/BaselineSafetyTests.cs | 11 ca stale plan, conflict runtime, rollback, missing, readonly và cross-root pointer. |
| Tạo | tests/SmartBackupMove.IntegrationTests/UnexpectedBackupExceptionTests.cs | 5 ca sửa exception review P5. |
| Tạo | docs/P6_PLAN_VI.md; docs/reports/TASK_06_REPORT.md | Kế hoạch và báo cáo. |
| Sửa | src/SmartBackupMove.Core/Models/BackupPlan.cs | Lưu Baselines trong plan. |
| Sửa | src/SmartBackupMove.Core/Models/PlannedFileAction.cs | PreviousMappingId. |
| Sửa | src/SmartBackupMove.Core/Models/PlanningEvidence.cs | Baselines của lượt xem trước. |
| Sửa | src/SmartBackupMove.Core/Models/CatalogRecords.cs | CatalogSequence suy ra từ rowid. |
| Sửa | src/SmartBackupMove.Core/Planning/ConflictPolicy.cs | Bảng quyết định §7.1, giữ quy tắc tên phiên bản. |
| Sửa | src/SmartBackupMove.Core/Planning/BackupPlanner.cs | Ưu tiên Conflict/Blocked, version và digest baseline. |
| Sửa | src/SmartBackupMove.Infrastructure/Planning/PlanningService.cs | Đọc snapshot P4 và kiểm baseline chỉ đọc. |
| Sửa | src/SmartBackupMove.Infrastructure/Persistence/SqliteBackupCatalog.cs | Snapshot reader dùng chung, readonly preview, Invalid, previous pointer transaction, job Conflict. |
| Sửa | src/SmartBackupMove.Infrastructure/Backup/BackupExecutor.cs | Baseline preflight, bắt lỗi bất ngờ trước DisposeAsync, ghi trạng thái rõ. |
| Sửa | src/SmartBackupMove.Infrastructure/Backup/SafeCopyService.cs | Giữ/xác minh baseline khi chạy, Conflict/Invalid, PreviousMappingId. |
| Sửa | src/SmartBackupMove.Infrastructure/Storage/BackupStoreSession.cs | Cho reader dùng lại ReadOwner internal, không đổi format/hợp đồng marker. |
| Sửa | src/SmartBackupMove.WinForms/MainForm.cs; src/SmartBackupMove.WinForms/MainForm.Designer.cs | Thông báo Conflict và trạng thái P6. |
| Sửa | tests/SmartBackupMove.IntegrationTests/PlanningServiceTests.cs | Staging theory kiểm cả kho hợp lệ và .smartbackup lạ. |
| Sửa | README.md; docs/DECISIONS.md | Cách dùng, giới hạn P6 và lý do immutable readonly. |

Chứng cứ sinh thêm: docs/reports/P6_*.log và docs/reports/TestResults/P6_Final/*.trx. Không sửa CatalogSchema, SqliteDatabase, package/lockfile hoặc SPEC; không tạo storage song song.

## 3. Lệnh đã chạy và kết quả THỰC TẾ

Chạy PowerShell tại C:\Users\HUYNH HAU\source\PMSaoLuDuLieu\SmartBackupMove, SDK 10.0.401 hiện có. Native integration tests chạy ngoài sandbox sau approval tự động vì metadata chain bị sandbox hạn chế. Không cài SDK/package mới, không mở UI.

```powershell
dotnet build SmartBackupMove.sln -c Debug --no-restore
```

Output cuối, exit 0, P6_BUILD.log:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Time Elapsed 00:00:02.43
```

```powershell
dotnet test SmartBackupMove.sln --no-restore --logger trx --results-directory docs\reports\TestResults\P6_Final --verbosity minimal
```

Output cuối sau mọi thay đổi code/test, exit 0, P6_TEST.log:

```text
Passed! - Failed: 0, Passed: 102, Skipped: 0, Total: 102 - SmartBackupMove.Core.Tests.dll
Passed! - Failed: 0, Passed: 231, Skipped: 0, Total: 231 - SmartBackupMove.IntegrationTests.dll
```

Tổng **333 pass / 0 fail / 0 skip**. Tăng 35 ca so với P5 (298): 34 ca mới và thêm một nhánh theory staging hồi quy. Integration khoảng 21 giây. TRX: HUYNH_HAU_DESKTOP-4968L2S_2026-12-12_22_47_03_net10.0.trx và ...22_47_04_net10.0.trx.

```powershell
dotnet msbuild tests\SmartBackupMove.IntegrationTests\SmartBackupMove.IntegrationTests.csproj -getProperty:TargetFramework
```

Output **net10.0-windows**, lưu P6_TARGET_FRAMEWORK.log. Build/test dùng assembly trong bin/Debug/net10.0-windows; IntegrationAssembly_TargetsNet10Windows pass, kiểm TargetFrameworkAttribute và TargetPlatformAttribute. Nhãn net10.0 của test runner là runtime, không thay đổi Windows target.

Các vòng chứng minh lỗi và kiểm chứng:

| Lệnh/filter với dotnet test --no-restore --verbosity minimal | Kết quả thực tế |
|---|---|
| UnexpectedBackupExceptionTests | RED 4 fail: Crypto thoát executor và progress lỗi không đổi operation; P6_RED_UNEXPECTED.log. GREEN ban đầu 4 pass, P6_GREEN_UNEXPECTED.log. Thêm disposed-staging sau đó RED trong nhóm Safety; cuối cả 5 pass. |
| BaselinePolicyTests hoặc BaselineBackupTests | RED Core 7 fail/2 pass, Integration 5 fail/1 pass; P6_RED_BASELINE.log. GREEN Core 9 + Integration 10 (gồm exception tests), P6_GREEN_BASELINE.log. |
| BaselineSafetyTests hoặc UnexpectedBackupExceptionTests | RED 4 fail/11 pass (job chưa Conflict, stale plan chưa dừng trước ghi, ObjectDisposed staging bị Failed); P6_RED_SAFETY.log. Sau sửa, filter Baseline hoặc Unexpected có Core 9 + Integration 21 pass; P6_GREEN_SAFETY.log. |
| ClockRollback | RED 1 fail chọn nhầm PreviousMappingId; P6_RED_CLOCK.log. GREEN trong toàn suite sau chọn bằng CatalogSequence. |
| BaselinePolicyTests hoặc PreviousMappingFromAnotherRoot | Core 11 + Integration 1 pass; P6_EXTRA_CHECKS.log. Ba test bổ sung trên hành vi đã GREEN, không tính là RED mới. |

Có lỗi build trung gian dùng nhầm TemporaryWorkspace.Root thay vì RootPath; đã sửa test trước chạy RED hành vi, không tính lỗi build là RED. Lượt toàn suite đầu có StagingFile_IsNeverReuseTarget fail vì fixture .smartbackup không owner nay bị khóa. Đã giữ kiểm không reuse và mở rộng thành hai nhánh: kho hợp lệ → CopyNew, kho lạ → Blocked. Suite cuối cả hai pass, không bỏ/skip test.

**I/O thật và phần giả lập:**

| Test / nhóm | Loại kiểm thử |
|---|---|
| ChangedSource_CreatesLinkedVersionAndOldManifestStillResolves | I/O/SQLite thật, nguồn đổi sau backup; kiểm bytes cũ/mới, PreviousMappingId, mapping cũ bất biến và manifest cũ đọc được. |
| ExternalEdit_IsConflictEvenWhenSourceNewer (2 ca) | Sửa fixture đích thật, giữ size/time cũ; nguồn đổi hoặc không đổi, timestamp mới hơn. Preview Conflict, tree đích trước/sau bằng nhau. |
| ThreeUnchangedRuns_LinkMappingsWithoutAdditionalContent | Ba lần scan/backup thật; một location, ba mappings nối đúng chuỗi, lượt hai/ba không file mới. |
| DifferentSourceRootsWithSamePath_HaveSeparateHistory | Hai root thật có file.txt, cập nhật một root; kiểm PreviousMapping không trộn lịch sử. |
| RemovedAndRenamedSource_KeepsOldMappingsAndReusesContent; SourceAbsent_KeepsDestinationAndAllHistory | Rename/move fixture sang vị trí do fixture sở hữu, không xóa. Kiểm bản đích/lịch sử giữ nguyên và tên mới thêm mapping. |
| ClockRollback_DoesNotSelectAnOlderBaseline | SQLite thật; chỉ timestamp job bị chỉnh giả lập tương lai để mô phỏng đồng hồ lùi, không đổi đồng hồ máy. |
| ExternalEditAfterPreview_IsConflictAndInvalidatesLocation | Đích thật bị sửa giữa plan/run; operation/job Conflict, location Invalid, chỉ giữ mapping cũ và nguồn nguyên. |
| NewSuccessfulBaselineAfterPreview_RejectsBeforeAnyDataWrite (2 ca) | Hai plan thật, chạy plan mới rồi thử plan cũ; không có job/file result mới và tree đích không đổi. |
| BaselineIsHeldStableUntilNewMappingCommits | Hook thử mở writer thật trên baseline lúc tạo staging; Windows sharing violation chặn, backup vẫn thành công. |
| MappingRollback_DoesNotAdvanceHistory | SQL trigger RAISE tại SourceMappings sau rename thật; final giữ để recovery, mapping cũ không đổi, không tiến con trỏ lịch sử. |
| PreviousMappingFromAnotherRoot_IsRejectedInsideMappingTransaction | Catalog/transaction thật, đưa pointer khác root cố ý; không thêm location/mapping và journal vẫn ExistingVerified. |
| UnsafePreviewCatalog_BlocksWithoutWriting (3 ca) | Fixture WAL chứa bytes giả, writer.lock thật đang bận, hoặc SchemaInfo=999 giả lập. Cả ba khóa plan, không sửa tree. Ca writer bận loại writer.lock khỏi phép hash vì lock thật FileShare.None; các file khác vẫn so trước/sau. |
| UnexpectedException_RecordsOperationAndJobBeforeReturning (5 ca) | BackupFileIO/callback ném Crypto/ObjectDisposed có chủ đích tại ranh giới thật; không fake catalog. Mở lại SQLite kiểm trạng thái operation/job, ManifestDurable=0; SHA nguồn nguyên. |
| BaselinePolicyTests | Unit test thuần, dữ liệu record mô phỏng; không thay chứng cứ native. |

Toàn suite chạy lại test I/O thật 1 GiB P5:

```text
RealFileBytes=1073741824; ManagedBaselineBytes=10629640; ManagedPeakBytes=11066992; ManagedGrowthBytes=437352; BoundBytes=67108864
```

Managed memory tăng lấy mẫu 437.352 byte, dưới 64 MiB; không phải peak native/working set hay benchmark P10. Nguồn và đích được hash thật.

Rà bằng rg trong src cho File.Delete, Directory.Delete, FileMode.Create, overwrite:true, File.Move, Wait/Result, ReadAllBytes và catch rỗng, lưu P6_SAFETY_SCAN.log: không có delete/overwrite/Create/ReadAllBytes/catch rỗng. Chỉ File.Move overwrite:false ở dữ liệu và manifest P4. gate.Wait của session là worker nội bộ; UI dùng await using thông qua executor, không gọi sync Dispose. file.Result là property record, không Task.Result. P6_BASELINE_SCAN.log ghi các điểm readonly/immutable/PreviousMappingId/Invalid/sequence. Core không có I/O filesystem. Cleanup đệ quy chỉ trong fixture có marker, không trong executor.

## 4. Bảng các ca kiểm thử SPEC §16 liên quan nhiệm vụ này

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T01 | ThreeUnchangedRuns_LinkMappingsWithoutAdditionalContent; RemovedAndRenamedSource_KeepsOldMappingsAndReusesContent | Đạt reuse thật, không thêm nội dung, đủ mappings. |
| T03 | ChangedSource_CreatesLinkedVersionAndOldManifestStillResolves; Spec71_DecisionTable | Đạt phiên bản mới và lịch sử immutable, không sửa bản cũ. |
| T04 | FailedPrimary_NeverAuthorizesDependentMapping; SecondRunWithFreshPlan_CreatesZeroNewFilesAndKeepsAllMappings | Đạt hồi quy P5, dependency không tự có chứng cứ khi primary lỗi. |
| T06 | NewSuccessfulBaselineAfterPreview_RejectsBeforeAnyDataWrite; SourceChangedAfterPlan_RequiresRescanAndNeverCommits | Đạt stale baseline/source yêu cầu xem trước lại. |
| T07 | MissingBaseline_DoesNotSilentlyReplaceIt; ReuseCandidateChangedAfterPlan_IsNeverTrusted | Đạt thiếu/đổi ứng viên không được tin, giữ nguồn; không tự tạo lại bản thiếu theo phê duyệt cũ. |
| T08 | ExternalEdit_IsConflictEvenWhenSourceNewer; ExternalEditAfterPreview_IsConflictAndInvalidatesLocation | Đạt lúc preview và runtime; source newer không thắng Conflict, location runtime Invalid. |
| T09 | MappingRollback_DoesNotAdvanceHistory; UnexpectedException_RecordsOperationAndJobBeforeReturning; InjectedCopyFault_NeverCommitsAndKeepsSource | Đạt fault injection với I/O/SQLite thật, không báo job thành công khi lỗi. |
| T12 | CancellationDuringCopy_IsCancelledWithoutMapping | Đạt hồi quy P5; không dọn nguồn. Recovery/hủy restart đầy đủ thuộc P7. |
| T15 | UnicodeAndPathLongerThan260Characters_AreBackedUp; LatestBaseline_IgnoresUnfinishedJobsAndOtherRoots | Đạt I/O Unicode/path dài hồi quy; so root/path không phân biệt casing và không trộn nguồn. |
| T19 | UnsafePreviewCatalog_BlocksWithoutWriting(schema); các UntrustedManifest tests P4 | Đạt schema lạ bị khóa, không migrate khi preview; manifest validation hồi quy vẫn pass. |
| T23 | ThreeUnchangedRuns_LinkMappingsWithoutAdditionalContent; DifferentSourceRootsWithSamePath_HaveSeparateHistory | Đạt ba lượt không đổi, history tách root và giữ PreviousMapping đúng. |
| T24 | UnsafePreviewCatalog_BlocksWithoutWriting(busy); WriterLock_ExcludesAnotherProcess | Đạt writer bận làm preview bị khóa; một writer thật hồi quy P4. |
| T25 | ExternalEdit_IsConflictEvenWhenSourceNewer; UnsafePreviewCatalog_BlocksWithoutWriting; ScannerToPlanner_DryRunLeavesBothTreesUnchanged | Đạt tree/bytes trước sau preview không đổi, không tạo sidecar/kho. |

Các ca đặc thù P6 ngoài ID ma trận: DifferentSourceRootsWithSamePath_HaveSeparateHistory; PreviousMappingFromAnotherRoot_IsRejectedInsideMappingTransaction; ClockRollback_DoesNotSelectAnOlderBaseline; SourceAbsent_KeepsDestinationAndAllHistory; BaselineIdentityAndState_AreBoundToDeterministicPlanDigest đều pass. T10/T11 đầy đủ, T20/T21/T22 và Move native chưa thực hiện trong P6, tương ứng P7/P8/P9; không tính trạng thái journal hiện tại là bằng chứng recovery/restore/quarantine đã hoàn tất.

## 5. Những điểm lệch so với SPEC và lý do

- Không đổi schema nên không có migration mới: schema v2 sẵn PreviousMappingId, Invalid và index root/path; CatalogSequence chỉ đọc Jobs.rowid hiện có, không thêm cột/bảng hay cơ chế lưu trạng thái. Migration v1→v2 và test bảo toàn dữ liệu P4 vẫn được chạy lại trong 333 test. owner.json không đổi.
- Đích thiếu/không đủ chứng cứ trả Blocked/NeedsRescan, không tự giải quyết bằng copy mới ngoài kế hoạch đã duyệt. Khi đã có đúng bytes ở nơi khác, version mới có thể dùng location đó và thêm mapping nối lịch sử, không bắt buộc chép thêm nội dung trùng; vẫn giữ bản cũ.
- Preview không ghi Invalid vào catalog vì P0 dry-run cấm sửa cây đích. Nó đánh dấu Conflict/cần xem xét trong plan/UI. Khi người dùng đã xác nhận job và executor phát hiện sửa ngoài sau preview, location được ghi Invalid trong catalog. Không có nút tự quyết định thay người dùng.
- SQLite ReadOnly thuần không đủ giữ nguyên cấu trúc cây; test đã RED khi sidecar xuất hiện. Dùng immutable với các guard đã nêu; kho busy, WAL/journal còn bytes hoặc version không phải 2 bị khóa. Đây là giới hạn chủ động đến khi có đối soát P7, không xóa/bỏ qua WAL hay migrate trong preview. Nguồn chính thức và lý do lưu trong docs/DECISIONS.md.
- Các nhóm chức năng chính và lỗi review có log RED hành vi. Ba test bổ sung history/digest/cross-root pointer cùng một số test chốt invariant trên code đã GREEN là kiểm chứng hồi quy, không có RED riêng; không tuyên bố mọi test mới đều có một lượt RED độc lập.
- Không thêm tính năng P7–P10. UI chỉ cập nhật trạng thái, thông báo xung đột; không tạo luồng giải quyết conflict/restore/recovery trước phạm vi.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau

- P7 còn phải Inspect/reconcile staging/final/job dở, khóa backup khi recovery chưa đối soát và cung cấp hành động do người dùng chọn. Hiện lỗi giữ nguyên dữ liệu/journal, không có resume tự động hoặc hướng dẫn UI xử lý WAL dở. Không tự xóa WAL/journal để mở khóa preview.
- Khi kho hỏng/thiết bị mất khiến không ghi được trạng thái, executor trả lỗi ghi operation/job rõ ràng; không thể hứa persistence thành công khi chính persistence không khả dụng. Mappings/file đã commit không bị xóa. Terminal journal vẫn giữ ràng buộc máy trạng thái P4.
- CatalogSequence dựa thứ tự job của kho một writer hiện tại; không hỗ trợ ghép catalog, writer song song hoặc chỉnh tay thứ tự job. Timestamp không là bằng chứng nội dung; mọi reuse vẫn so bytes tại thời điểm chạy.
- P8 cần vòng backup→restore đầy đủ; P9 cần chứng cứ native hai volume trước mở Move. PreviousMappingId/ManifestDurable không tự cấp quyền dọn nguồn. Move/Dọn nguồn giữ khóa.
- Chưa mở UI theo P0; đã rà code và chạy policy tests, không coi đó là kiểm thử UI trực quan. Người dùng tự chạy giao diện. Chưa thử rút ổ/mất điện/đổi drive letter thật, FAT32/EFS/cloud provider thật; fault injection không thay thử nghiệm thiết bị.
- Test 1 GiB dùng bytes 0 và managed memory lấy mẫu; chưa benchmark 100.000 file/native working set/P10. Metadata ngoài luồng dữ liệu chính tiếp tục theo giới hạn MVP đã ghi trong các báo cáo cũ.
- Không commit Git hoặc publish. Cần review P6 theo quy trình dự án trước khi chuyển P7.
