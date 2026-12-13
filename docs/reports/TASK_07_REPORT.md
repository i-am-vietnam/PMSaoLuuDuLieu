# Báo cáo Nhiệm vụ 7 — Phục hồi sau gián đoạn và hủy

## 1. Tóm tắt đã làm

Thực hiện P0/P7, SPEC §11.4 và ba bổ sung review P5/P6. P1–P6 được người dùng xác nhận đã review đạt. Đã đọc prompt, SPEC, AGENTS.md, SAFETY_RULES_VI.md và báo cáo trước. Không commit/branch/push/publish, không mở UI, không thao tác dữ liệu thật; test I/O chỉ dùng TemporaryWorkspace có marker và giới hạn đường dẫn. Không thêm package/dependency sản phẩm. Giữ owner.json schema 1 đúng hợp đồng P2/P4; dùng catalog/journal/ManifestStore hiện có.

**Inspect và hành động có lựa chọn.** RecoveryService đọc job chưa đầy đủ, Operations, CleanupOperations và các location đã được mapping tham chiếu; đối chiếu file thật, root/volume, identity và toàn hash. Inspect không tự copy, rename, xóa, nhận mapping, vô hiệu location hay hoàn tất job. Kho có mục chưa đối soát khóa backup mới ở planner, executor và chính sách UI. Khi baseline bị sửa, giữ chẩn đoán Conflict của P6 thay vì làm mất thông tin dưới một thông báo Blocked chung.

Người dùng chọn nhận lại file cuối, xác minh staging rồi tiếp tục, bỏ đúng staging thuộc OperationId hoặc đánh dấu mồ côi giữ file. Hành động luôn Inspect mới và kiểm lại dưới writer lock. Root identity vừa Inspect được kiểm khi mở recovery session, trước mọi tạo lock/thư mục/catalog/migration; root lease giữ đến hết phiên. Nhận/resume yêu cầu identity staging được journal ghi lúc CreateNew, expected ContentKey và metadata; flush thiết bị thành công, đóng writer rồi mở lại/hash toàn file trước nâng StagingVerified, rename không overwrite và transaction mapping. Bỏ staging chỉ theo đúng tên OperationId, regular file một link và identity khớp, dùng handle; không có đường xóa nguồn. Thiếu chứng cứ giữ file và báo lỗi.

**Bổ sung 1 — manifest cho phần đã commit.** Job lỗi/hủy/crash có mapping nhưng chưa có manifest hoàn tất vẫn được liệt kê riêng, kể cả operation đã MappingCommitted. Không tự công bố manifest lúc mở app. Sau khi đối soát các operation chưa có mapping, người dùng chọn **Hoàn tất manifest cho phần đã commit**. Service giữ các handle bản đích ổn định, đọc lại toàn bytes để kiểm identity/hash theo mapping; chỉ xuất bản đích đạt. Bản mất/đổi phải được người dùng xác nhận vô hiệu location trước khi loại khỏi bản phần, có lỗi mô tả đường bị thiếu.

Manifest phần dùng schema 2, IsPartial=true, PublicationId riêng, ScanComplete=false và Errors ghi rõ **job chưa đầy đủ**. Tên `JobId.partial.PublicationId.json` không đè manifest chẩn đoán/manifest cũ. Dùng ManifestStore flush + rename không thay thế + đọc lại validate/đối chiếu rồi mới ghi PartialManifestId/RecoveryResolved vào Jobs. **ManifestDurable của job vẫn 0**, trạng thái Failed/Cancelled vẫn giữ. Lỗi/hủy giữa publication và ghi catalog không báo đã đối soát; file đã công bố được giữ làm chứng cứ.

**Bổ sung 2 — WAL sau crash.** Preview vẫn từ chối WAL chưa đối soát và không tạo `.smartbackup`, lock hay sidecar. Test phát hiện chỉ mở SQLite đọc WAL cũng có thể sửa SHM; Inspect chuyển sang đọc DB+WAL qua snapshot temp GUID có marker/token do chính phiên tạo, giữ nguyên DB/WAL/SHM gốc. Snapshot là bản đọc tạm, không lưu trạng thái recovery song song. Kiểm header/ranh giới frame và để SQLite xác nhận/checkpoint trên bản tạm; số frame được xác nhận phải bằng toàn file. Header hỏng, frame bị cắt, checksum hỏng hoặc tail không xác nhận đầy đủ đều dừng và giữ kho.

Chỉ khi người dùng xác nhận **Đối soát kho / checkpoint WAL**, service lấy writer lock, mở catalog gốc ở chế độ ghi rồi để SQLite checkpoint WAL hợp lệ. Không File.Delete WAL/SHM gốc, không dùng immutable để bỏ WAL còn dữ liệu, không tự áp dụng page WAL. Test tiến trình con crash tạo WAL thật đã đi đủ chuỗi: preview khóa → Inspect không sửa cây → đối soát có writer → preview chạy lại → mapping và giá trị chỉ có trong WAL còn đầy đủ. Cơ sở kỹ thuật: [định dạng WAL SQLite](https://www.sqlite.org/fileformat2.html#walformat), [kết quả wal_checkpoint](https://www.sqlite.org/pragma.html#pragma_wal_checkpoint).

**Bổ sung 3 — quyết định baseline.** Chưa cho mapping của job chưa hoàn tất làm baseline, kể cả sau đối soát. Baseline vẫn theo `(SourceRootId, SourceRelativePath)` từ job BackupVerified có ManifestDurable=1, giữ PreviousMappingId/CAS của P6. RecoveryResolved chỉ nghĩa là người dùng đã xử lý công việc đang chờ. Manifest phần có thể bỏ mapping mất bản sao và không chứng minh mọi đường nguồn đã được sao lưu; dùng nó như lần sao lưu thành công sẽ cần quy tắc chọn theo từng file, loại mapping bị bỏ, kiểm chuỗi PreviousMappingId và biểu diễn phần chưa đủ bằng chứng. Giữ chính sách cũ bảo toàn các dòng §7.1: đích sửa vẫn Conflict; thiếu chứng cứ vẫn khóa; nguồn mất không mirror; lịch sử cũ không đổi. Test ExplicitRecovery_CommitsOwnedFileAndPublishesPartialManifest kiểm baseline vẫn null sau partial. Lần backup mới được phép reuse file đã có sau so bytes/hash mới như P5, nhưng không suy ra baseline hay quyền cleanup từ partial.

**Schema và UI.** Migration DB v3 thêm bằng chứng staging/kết quả đối soát vào các bảng hiện có, có test v2→v3 và hồi quy v1→v3 bảo toàn dữ liệu; owner không đổi. Journal cũ thiếu key/staging identity không được tự nhận/xóa staging. Form **Công việc chưa hoàn tất** chỉ kiểm khi chọn/mở đích đã biết, các nút ghi có xác nhận Yes/No mặc định Không. MainForm/RecoveryForm yêu cầu hủy khi đóng và chỉ Close sau khi task kết thúc; không Wait/Result trên UI, mọi recovery session dùng await using/DisposeAsync. Không tự mở UI để kiểm tra.

## 2. Danh sách file tạo mới / sửa

Đường dẫn dưới đây tương đối với `SmartBackupMove/`.

**Tạo mới:**

```text
src/SmartBackupMove.Core/Models/RecoveryModels.cs
src/SmartBackupMove.Infrastructure/Recovery/RecoveryService.cs
src/SmartBackupMove.Infrastructure/Recovery/RecoveryService.Actions.cs
src/SmartBackupMove.Infrastructure/Persistence/SqliteBackupCatalog.Recovery.cs
src/SmartBackupMove.Infrastructure/Persistence/InspectionCatalogCopy.cs
src/SmartBackupMove.WinForms/RecoveryForm.cs
tests/SmartBackupMove.CrashHost/SmartBackupMove.CrashHost.csproj
tests/SmartBackupMove.CrashHost/Program.cs
tests/SmartBackupMove.CrashHost/packages.lock.json
tests/SmartBackupMove.IntegrationTests/RecoveryInspectionTests.cs
tests/SmartBackupMove.IntegrationTests/RecoveryMigrationTests.cs
tests/SmartBackupMove.IntegrationTests/RecoveryActionTests.cs
tests/SmartBackupMove.IntegrationTests/RecoveryGateTests.cs
tests/SmartBackupMove.IntegrationTests/RecoveryBoundaryTests.cs
tests/SmartBackupMove.IntegrationTests/PartialManifestTests.cs
tests/SmartBackupMove.IntegrationTests/CleanupInspectionTests.cs
docs/P7_PLAN_VI.md
docs/reports/TASK_07_REPORT.md
```

**Sửa:**

```text
src/SmartBackupMove.Core/Models/BackupManifest.cs
src/SmartBackupMove.Core/Models/CatalogRecords.cs
src/SmartBackupMove.Core/Planning/BackupAvailability.cs
src/SmartBackupMove.Infrastructure/Backup/BackupExecutor.cs
src/SmartBackupMove.Infrastructure/Backup/BackupFileIO.cs
src/SmartBackupMove.Infrastructure/Backup/SafeCopyService.cs
src/SmartBackupMove.Infrastructure/Persistence/CatalogSchema.cs
src/SmartBackupMove.Infrastructure/Persistence/SqliteBackupCatalog.cs
src/SmartBackupMove.Infrastructure/Persistence/SqliteDatabase.cs
src/SmartBackupMove.Infrastructure/Persistence/SqliteOperationJournal.cs
src/SmartBackupMove.Infrastructure/Planning/PlanningService.cs
src/SmartBackupMove.Infrastructure/Storage/BackupStoreSession.cs
src/SmartBackupMove.Infrastructure/Storage/ManifestStore.cs
src/SmartBackupMove.Infrastructure/Windows/NativeMethods.cs
src/SmartBackupMove.WinForms/MainForm.cs
src/SmartBackupMove.WinForms/MainForm.Designer.cs
tests/SmartBackupMove.Core.Tests/BackupAvailabilityTests.cs
tests/SmartBackupMove.IntegrationTests/CatalogRecoveryTests.cs
tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj
README.md
docs/DECISIONS.md
```

Ngoài ra tạo log `docs/reports/P7_*.log` và hai TRX tại `docs/reports/TestResults/P7_Final/`. CrashHost chỉ là executable kiểm thử net10.0-windows, được build qua ProjectReference của IntegrationTests; không thêm ứng dụng sản phẩm hay package mới. CatalogRecoveryTests đổi kỳ vọng version mới và dùng INSERT cột tường minh để test FK vẫn kiểm đúng lỗi FK, không bị sai số cột sau migration.

## 3. Lệnh đã chạy và kết quả THỰC TẾ

Thư mục chạy: `C:\Users\HUYNH HAU\source\PMSaoLuDuLieu\SmartBackupMove`. SDK 10.0.401. Native test được chạy ngoài sandbox sau cấp quyền của công cụ, vẫn chỉ fixture có marker. Restore locked đầu bị NU1900 do sandbox không truy cập được dữ liệu vulnerability NuGet; chạy lại cùng lệnh với quyền truy cập mạng của công cụ đã thành công, không tắt audit hoặc đổi package.

```powershell
dotnet restore SmartBackupMove.sln --locked-mode
dotnet build SmartBackupMove.sln -c Debug --no-restore
dotnet test SmartBackupMove.sln --no-restore --logger trx --results-directory docs/reports/TestResults/P7_Final
dotnet msbuild tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj -getProperty:TargetFramework,TargetPlatformIdentifier,TargetPlatformVersion
rg -n 'File\.Delete|Directory\.Delete|DeleteStagingByHandle|\.Wait\(|\.Result\b|File\.(Move|Copy)|FileMode\.Create\b' src
```

Output cuối (P7_BUILD.log, P7_TEST.log, P7_TARGET_FRAMEWORK.log):

```text
Restore: Restored 3 projects; 3 of 6 projects are up-to-date for restore.
Build succeeded.
    0 Warning(s)
    0 Error(s)

Passed! - Failed: 0, Passed: 103, Skipped: 0, Total: 103 - Core.Tests
Passed! - Failed: 0, Passed: 263, Skipped: 0, Total: 263 - IntegrationTests
Tổng: 366 passed, 0 failed, 0 skipped.

TargetFramework: net10.0-windows
TargetPlatformIdentifier: Windows
TargetPlatformVersion: 7.0
```

Console runner rút gọn hậu tố ở dòng kết quả thành `(net10.0)`; đường DLL build là `bin/Debug/net10.0-windows`. Test `TestAssembly.IntegrationAssembly_TargetsNet10Windows` kiểm cả TargetFrameworkAttribute v10.0 và TargetPlatformAttribute Windows và đã qua trong suite cuối. Không đổi IntegrationTests về net10.0 thuần.

Thêm 33 ca so với P6: 1 Core và 32 Integration. Test file thật 1 GiB cũng qua: `RealFileBytes=1073741824; ManagedBaselineBytes=10876960; ManagedPeakBytes=11319296; ManagedGrowthBytes=442336; BoundBytes=67108864` (TRX cuối). Đây là mẫu đo managed memory trong test, không phải cam kết RAM toàn tiến trình.

Các lượt TDD có log; test được chạy fail hành vi trước triển khai, không tính lỗi build là RED:

| Log / filter tương ứng khi chạy dotnet test --no-restore | Kết quả lúc đó | Ý nghĩa |
|---|---|---|
| P7_RED_INSPECT / RecoveryInspectionTests | 6 fail, 0 pass | Chưa có Inspect đúng crash/WAL. |
| P7_RED_MIGRATION / RecoveryMigrationTests | 1 fail | DB còn v2, kỳ vọng v3. |
| P7_INSPECT_READONLY_DIAGNOSTIC | 5 fail | Inspect trực tiếp bằng SQLite đã làm thay đổi SHM; sửa bằng snapshot tạm. |
| P7_GREEN_INSPECT | 7 pass, 0 fail | Crash/Inspect/WAL/migration thời điểm đó. |
| P7_RED_ACTIONS / RecoveryActionTests | 6 fail, 4 pass | Hành động phục hồi chưa thực hiện; ca âm đã fail-closed. |
| P7_GREEN_ACTIONS | 29 pass, 2 fail | Hai test cũ giả định schema2/số cột; đã sửa kỳ vọng test, không che lỗi FK. |
| P7_RED_GATE / RecoveryGateTests, PartialManifestTests | 1 fail, 4 pass | Chưa khóa plan/executor khi còn recovery. |
| P7_GREEN_GATE | 36 pass, 0 fail | Gate, actions, partial và catalog hồi quy. |
| P7_RED_UI_POLICY / BackupAvailabilityTests | 1 fail, 2 pass | Chính sách nút chưa xét recovery pending. |
| P7_RED_CLEANUP_INSPECT / CleanupInspectionTests | 3 fail | Chưa có mô tả ba hiện trạng cleanup. |
| P7_RED_REVIEW_BOUNDARIES / RecoveryBoundaryTests | 4 fail | Root thay sau Inspect bị ghi; staging Copying chưa flush mà có thể tiếp tục. |
| P7_GREEN_REVIEW_BOUNDARIES / RecoveryBoundaryTests, RecoveryActionTests | 14 pass, 0 fail | Sửa hai finding review độc lập. |
| P7_RED_CORRUPT_WAL / CorruptWal_ | 3 fail | SQLite đã im lặng bỏ qua WAL/tail hỏng. |
| P7_GREEN_WAL_BOUNDARIES / RecoveryInspectionTests, RecoveryBoundaryTests | 13 pass, 0 fail | Từ chối WAL hỏng, WAL hợp lệ vẫn phục hồi. |
| P7_TEST_PRE_REVIEW / toàn solution | 103 Core + 256 Integration pass | Sau sửa ba hồi quy P6 về Conflict. |
| P7_TEST / toàn solution cuối | 103 Core + 263 Integration pass | Bao gồm mọi sửa review và WAL hỏng. |

Lượt toàn solution đầu trước sửa cổng recovery có ba ca P6 thất bại do hiện Blocked thay Conflict. Đã sửa để giữ Conflict cho baseline bị đổi, đồng thời vẫn khóa job chưa đối soát; toàn suite cuối qua. Không gọi các log mang tên GREEN nhưng còn fail là thành công.

**Phân biệt phương pháp kiểm thử:**

- **I/O và crash thật:** CrashHost chạy tiến trình dotnet riêng trong fixture đã kiểm marker, tự Kill tại năm checkpoint copy/commit và một checkpoint WAL. Parent khởi tạo RecoveryService mới, đọc SQLite/identity/hash thật và so cấu trúc + hash cây trước/sau Inspect. Adopt/resume/discard/partial/WAL checkpoint đều thao tác file/SQLite/handle Windows thật trong fixture.
- **Fault injection:** PublicationFaultIO ném IOException hoặc hủy sau manifest phần đã được công bố; FlushIO ném lỗi flush trước promotion; SecondFileFaultIO gây lỗi file thứ hai; CancelAfterMappingIO hủy sau mapping đầu. Trường hợp staging Copying có đủ bytes cache được dựng bằng ghi vào đúng staging identity sau crash, không giả vờ đã chứng minh mất điện.
- **Fixture mô phỏng trạng thái:** CleanupInspectionTests chèn journal CleanupIntent bằng SQL và đặt file thật ở nguồn/quarantine; wrong volume sửa VolumeId catalog. Root bị thay giữa Inspect và open là Directory.Move thật trong cùng TemporaryWorkspace. Migration tạo schema v2 thật rồi mở v3. Các ca này không chứng minh native quarantine hai volume hay rút ổ vật lý.

Rà mã an toàn (P7_SAFETY_AUDIT.log): File.Move đều overwrite:false; không có FileMode.Create ghi đè. File.Delete chỉ dọn năm tên cố định trong snapshot temp riêng, marker/token + absolute boundary, Directory.Delete recursive:false. DeleteStagingByHandle chỉ gọi sau kiểm ownership tại recovery discard. Hai gate.Wait nằm trong worker/session Dispose; UI dùng DisposeAsync, không Wait/Result. Các `.Result` còn xuất hiện trong grep là thuộc tính kết quả file, không phải Task.Result.

## 4. Bảng các ca kiểm thử SPEC §16 liên quan

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T03 | BaselineBackupTests.ExternalEdit_IsConflictEvenWhenSourceNewer; BaselineSafetyTests.ExternalEditAfterPreview_IsConflictAndInvalidatesLocation | Đạt — hồi quy P6, giữ Conflict và nguồn. |
| T10 | RecoveryActionTests.WrongVolume_InspectionAndReconciliationDoNotWrite; RecoveryBoundaryTests.RootReplacedAfterInspect_RefusesBeforeAnyReplacementStoreWrite | Đạt trong fixture — volume mismatch mô phỏng và root substitution thật, không ghi kho thay thế. |
| T10 | Rút ổ/đổi ký tự ổ vật lý | Chưa chạy — không thao tác ổ/dữ liệu thật; test trên không thay chứng cứ tháo thiết bị. |
| T11 | RecoveryInspectionTests.ProcessCrash_RestartInspectionIsReadOnlyAndFindsDurableState (5 dữ liệu); RealCrashWal_ExplicitReconciliationRestoresPreviewWithoutLosingCatalogRows | Đạt — tiến trình con bị kill thật, Inspect không đổi cây và không tự chạy tiếp. |
| T11 | RecoveryActionTests.ExplicitRecovery_CommitsOwnedFileAndPublishesPartialManifest; ReplacedFileWithSameBytes_IsNotOwnedByOperation; ExplicitAbandon_OnlyAffectsSelectedOperation | Đạt — adopt/resume và từ chối file khác identity, discard đúng operation/orphan giữ file. |
| T11 | RecoveryGateTests.PendingRecovery_BlocksNewPlanAndExecutorBeforeWriting; BackupAvailabilityTests.PendingRecovery_DoesNotAllowBackup | Đạt — service/planner/chính sách nút khóa. |
| T11 | RecoveryInspectionTests.CorruptWal_RefusesReconciliationWithoutChangingOriginalTree (header/truncated/checksum) | Đạt — giữ WAL/SHM gốc và lỗi rõ. |
| T11 | RecoveryBoundaryTests.CopyingStage_FlushMustSucceedBeforePromotionOrRename | Đạt — lỗi flush không promotion/rename/mapping; flush thành công mới tiếp tục. |
| T12 | SafeCopyTests.CancellationDuringCopy_IsCancelledWithoutMapping; RecoveryActionTests.CancelledJob_WithCommittedMappings_CanOnlyExportVerifiedPartial; PartialManifestTests.FailureAfterDurablePartialPublication_DoesNotClaimResolution | Đạt — hủy copy, job có phần commit, hủy publication không báo hoàn tất. |
| T12 | Đóng MainForm/RecoveryForm đang làm việc bằng UI thật | Chưa chạy — không tự mở UI; đã rà FormClosing cancel và đóng sau task, không Wait/Result. |
| T19 | ManifestStoreTests.UntrustedManifest_RejectsUnsafeSourceAndDestinationPaths; UntrustedManifest_RejectsInvalidRequiredValues; PartialManifestTests.PartialPublication_DoesNotOverwriteDiagnosticManifest | Đạt — reader validate cũ còn qua; manifest phần tách publication, không overwrite. |
| T21 | CleanupInspectionTests.CleanupRestart_OnlyObservesIdentityAndNeverContinuesMove | Đạt phần Inspect — ba fixture journal/file thật; nguồn/quarantine được giữ. |
| T21 | Crash native sau quarantine và hoàn tác hai volume | Chưa chạy — service Move/undo và chứng cứ hai volume thuộc P9; UI vẫn khóa Move. |
| T23 | SafeCopyTests.SecondRunWithFreshPlan_CreatesZeroNewFilesAndKeepsAllMappings; BaselineBackupTests.ThreeUnchangedRuns_LinkMappingsWithoutAdditionalContent | Đạt — hồi quy không tạo nội dung thừa. |
| T24 | BackupStoreTests.SecondWriter_IsRejectedUntilFirstSessionCloses; WriterLock_ExcludesAnotherProcess | Đạt — hàng rào writer thật còn nguyên. |
| T25 | ProcessCrash_RestartInspectionIsReadOnlyAndFindsDurableState; RealCrashWal_ExplicitReconciliationRestoresPreviewWithoutLosingCatalogRows; BaselineSafetyTests.UnsafePreviewCatalog_BlocksWithoutWriting | Đạt — Inspect/preview không đổi cấu trúc/bytes kho; WAL chỉ ghi sau action rõ ràng. |

**Bảng điểm gián đoạn bắt buộc:**

| Điểm gián đoạn | Trạng thái thấy được sau khởi động lại | Test |
|---|---|---|
| Sau CopyIntent, trước tạo staging | Operation CopyIntent; không staging/final/mapping; job chưa đầy đủ, giữ nguồn. | ProcessCrash_RestartInspectionIsReadOnlyAndFindsDurableState("AfterCopyIntent", …) — kill thật. |
| Đang copy | Copying; staging có thể dở; không final/mapping; chỉ kiểm, không tự tiếp tục. | Cùng test, "DuringCopy" — kill thật. |
| Staging đã xác minh, chưa rename | StagingVerified, staging còn; đề xuất verify rồi resume/discard/orphan theo bằng chứng. | Cùng test, "AfterStagingVerified"; ExplicitRecovery…("AfterStagingVerified", ResumeStaging). |
| Sau rename, trước mapping | Journal vẫn StagingVerified, staging không còn, final có; kiểm đúng identity/hash rồi mới cho adopt. | Cùng test, "AfterRename"; ExplicitRecovery…("AfterRename", AdoptFinal). |
| Sau mapping, trước manifest | MappingCommitted và final; job không ManifestDurable, có mục job chưa đầy đủ. | Cùng test, "AfterMapping"; PartialManifestTests. |
| Job hủy sau mapping đầu | Job Cancelled, mapping đầu giữ; operation còn lại cần đối soát; chỉ xuất manifest phần rõ chưa đầy đủ. | CancelledJob_WithCommittedMappings_CanOnlyExportVerifiedPartial. |
| Manifest phần bền vững nhưng catalog chưa ghi publication | File partial còn, PartialManifestId null, RecoveryResolved=false, ManifestDurable=false; không báo thành công. | FailureAfterDurablePartialPublication_DoesNotClaimResolution (lỗi và hủy chèn). |
| Mapping còn, bản đích mất/đổi | MissingLocation; Inspect chưa sửa catalog. Chọn vô hiệu mới Invalid; manifest phần loại bản thiếu kèm lỗi. | MissingCommittedFile_IsOnlyInvalidatedByUserAction; PartialPublication_ExcludesMissingMappingAfterExplicitInvalidation. |
| Crash SQLite để WAL chưa checkpoint | Preview khóa, Inspect báo RequiresReconciliation; chỉ đối soát rõ ràng mới checkpoint và mở lại preview đầy đủ. | RealCrashWal_ExplicitReconciliationRestoresPreviewWithoutLosingCatalogRows — WAL thật từ tiến trình kill. |
| CleanupIntent, nguồn còn nguyên | “Chưa dọn”, SourceMatches=true, QuarantineMatches=false, không action đổi nguồn. | CleanupRestart_OnlyObservesIdentityAndNeverContinuesMove("source", …) — journal fixture. |
| Đã vào quarantine nhưng journal chưa ghi thành công | “Đã vào quarantine”, nhận identity/hash theo OperationId, giữ file và chỉ báo; hoàn tác để P9. | Cùng test, "quarantine" — journal fixture + move file test, chưa phải crash service P9. |
| Cả nguồn/quarantine khác dự kiến | “Dừng kiểm tra”, không suy đoán và không tiếp tục Move. | Cùng test, "different" — journal fixture. |

## 5. Những điểm lệch so với SPEC và lý do

- P7 yêu cầu chèn exception ở năm điểm; đã dùng checkpoint và **kill tiến trình thật** để có trạng thái durable thực tế, mạnh hơn riêng một lần ném lỗi được catch. Fault injection bổ sung cho flush/publication/hủy; không coi kill tiến trình là thử mất điện phần cứng.
- Thêm migration v3 là cần thiết: schema v2 chỉ có source identity, không có staging identity/expected key để nhận file cuối an toàn sau restart. Các cột v3 nằm trong catalog/journal cũ, giữ dữ liệu và owner schema1; không thêm cơ chế trạng thái song song. Manifest phần cần schema2/publication riêng để không biểu diễn sai job đầy đủ hay ghi đè manifest có trước; full manifest schema1 vẫn tương thích.
- Inspect có tạo snapshot **ngoài cây nguồn/đích** khi có WAL, vì mở SQLite trực tiếp đã làm thay đổi SHM trong test. Chỉ bản scratch được checkpoint/dọn; kho gốc giữ nguyên. Snapshot chứa DB+WAL và không lưu quyết định recovery. Đây là giải pháp cho Inspect không ghi vào kho, không phải ngoại lệ cho preview tạo `.smartbackup`.
- Location mất được **đề xuất** Invalid ngay khi Inspect, nhưng chỉ persist Invalid khi user chọn hành động. Tôn trọng yêu cầu khởi động chỉ kiểm tra, không âm thầm ghi catalog.
- Ba dòng cleanup của §11.4 chỉ kiểm/giải thích hiện trạng và khóa; chưa cung cấp hoàn tác quarantine vì source rename/undo là P9, P8 chưa có. Không làm trước P9 để có nút hoạt động. Chứng cứ native hai volume/undo chưa được tính đạt.
- Baseline của partial không bật theo quyền lựa chọn của yêu cầu bổ sung 3; lý do và test giữ nguyên bất biến đã nêu ở mục 1.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau

- P8 cần đọc cả manifest đầy đủ schema1 và manifest phần schema2, hiển thị rõ thiếu đường/mapping; restore không được biến partial thành job đầy đủ. P9 vẫn khóa đến khi P7/P8 review đạt và có chứng cứ NTFS hai volume/quarantine/undo. CleanupIntent hay RecoveryResolved không là token dọn nguồn.
- WAL hỏng/tail chưa commit/tail cũ mà SQLite không xác nhận đủ toàn file, rollback journal còn bytes, schema cũ không đọc được hoặc kho đang có writer đều dừng có lỗi, giữ nguyên kho. Chính sách kiểm toàn physical WAL bảo thủ có thể từ chối cả tail cũ còn lại sau chu kỳ WAL hợp lệ; chưa có công cụ sửa/cắt tail tự động. Không xóa WAL/SHM để “mở khóa”.
- Journal legacy thiếu staging proof chỉ cho orphan/giữ file, không tự suy diễn ownership. File temp manifest/publication chưa được catalog xác nhận và file orphan được giữ; chưa có công cụ garbage collection. Crash giữa Inspect có thể để lại thư mục snapshot temp có marker; chưa tự xóa snapshot của phiên cũ.
- Test mô phỏng volume mismatch không thay cho rút ổ thực tế. Chưa chạy UI trực quan/FormClosing bằng cửa sổ, mất điện phần cứng, thiết bị/network share/cloud provider thật. Chỉ fixture NTFS cục bộ và chính sách/native handles đã được kiểm chứng như mục 4.
- Inspect đọc/hash các location tham chiếu và sao catalog/WAL khi cần, có thể tốn I/O với kho lớn; hỗ trợ CancellationToken nhưng chưa benchmark recovery lớn. Flush(true) có thể chờ thiết bị và không hủy giữa syscall; UI chờ bất đồng bộ. Không cam kết flush/rename sống sót mọi lỗi phần cứng.
- Rà độc lập chỉ đọc tìm hai finding Important: root/volume được kiểm quá muộn và early staging chưa flush. Đã viết test RED, sửa và xác minh GREEN/toàn suite. Yêu cầu reviewer rà lại bản sửa bị gián đoạn bởi giới hạn sử dụng của agent; không tuyên bố đã có vòng review độc lập cuối sau sửa. Không còn test fail trong lần xác minh cuối; cần review mốc P7 theo quy trình dự án trước khi chuyển P8.
- Không có Git repository để lấy diff theo mốc trong workspace hiện tại; không init/commit/branch hoặc đổi cấu hình Git. Danh sách file và log được ghi để người dùng review.
