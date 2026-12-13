# Báo cáo nhiệm vụ 04 — Catalog SQLite, journal và manifest

Ngày: 12/12/2026. Phạm vi P0/P4, SPEC §11. P1/P2/P3 đã được người dùng xác nhận review đạt. Không commit, branch, push, publish hoặc mở UI. Mọi thử nghiệm I/O chỉ dùng TemporaryWorkspace do test tự tạo, có marker sở hữu.

## 1. Tóm tắt đã làm.

- Thêm Microsoft.Data.Sqlite **11.0.1** vào Infrastructure; bật Central Package Management, chuyển bốn package test hiện hữu sang khai báo tập trung và tạo năm packages.lock.json để khóa cả graph dependency/content hash. Restore locked-mode và build thực tế đạt. Quyết định/nguồn chính thức ghi trong `docs/DECISIONS.md`.
- Core có records catalog/manifest, IBackupCatalog, IOperationJournal và bảng chuyển OperationState thuần: nhánh copy/reuse, trạng thái dừng và nhánh cleanup trong SPEC. Cấm nhảy Planned→SourceQuarantined, đi ngược hoặc dùng sai action branch. Không thêm filesystem/SQLite vào Core.
- BackupStoreSession chỉ được tạo qua OpenForBackupAsync, giữ lease directory no-reparse và writer.lock FileShare.None suốt phiên. Constructor private chặn bỏ qua factory; có DisposeAsync. Tạo kho mới bằng CreateNew/exclusive directory; `.smartbackup` thiếu/sai marker bị từ chối trước mọi ghi lock/thư mục con, không nhận làm chủ hoặc ghi đè.
- **Giữ nguyên hợp đồng owner.json P2**: StoreId GUID khác rỗng, SchemaVersion=1, CreatedUtc UTC offset 0, MachineName không rỗng. Test tạo kho P4 rồi FileScanner P2 quét và nhận đúng marker; không đổi FileScanner hoặc hợp đồng marker. Owner version 1 độc lập với DB version 2.
- SQLite schema có Jobs, Roots, ContentLocations, SourceMappings, Operations, CleanupOperations và SchemaInfo. ContentKey index không UNIQUE; uniqueness theo root/path hoặc job/source. FK bật thật; WAL, synchronous=FULL trên connection sản phẩm. v1→v2 giữ roots/jobs/location/mapping/operation; version cao hơn bị từ chối qua probe ReadOnly trước mở ghi/migrate.
- SqliteBackupCatalog commit location + mapping + operation state + job status trong một transaction. Trigger/FK kiểm location Committed, key/job/root/operation phù hợp; lỗi giữa transaction không để lại location mồ côi, mapping hoặc journal tiến quá bước. SourceMappings bất biến; PreviousMappingId dành cho phiên bản sau.
- SqliteOperationJournal commit intent trước khi trả về; test quan sát intent bằng connection khác trước side effect. Lỗi SQLite trigger khiến intent rollback và caller không tạo side effect. P4 không đặt ManifestDurable=1, không trả token/quyền cleanup, không thực thi hoặc tự chạy lại journal.
- ManifestStore JSON UTF-8 schema 1 có JobId/PlanId/digest, root identities, mode/UTC/scan/errors và mọi mapping nguồn → ContentKey/đích/trạng thái xác minh/original metadata. Validate dữ liệu không tin trước đọc/ghi; từ chối schema/required fields/null/key/enum/path sai, JSON field lặp, rooted/traversal/device/ADS/reserved name, staging, source trùng và mapping mâu thuẫn.
- Manifest ghi temp CreateNew trong manifests, FlushAsync + Flush(true), rồi File.Move overwrite:false cùng thư mục. Hủy/lỗi không công bố final; không ghi đè manifest đã có. Temp dở để recovery giai đoạn sau, không tự xóa.
- **Chưa nối catalog/session/manifest writer vào PlanningService, WinForms hoặc luồng sao lưu.** UI tiếp tục xem trước P3; test end-to-end xác nhận không tạo `.smartbackup` ở cả nguồn/đích. Chưa sao chép file dữ liệu, chưa bật Backup/Move/cleanup.

### Sửa sau review độc lập P4

Reviewer đọc-only phát hiện ba Important, không có Critical/Minor. Đã viết 13 test tái hiện, chạy thấy **13 fail đúng hành vi**, rồi sửa:

1. Kiểm attributes/link count trên **chính handle metadata được giữ**, không dựa vào handle đã đóng. Dùng chung helper metadata cho marker/manifest; database giữ no-delete handle. Trước mở ghi SQLite, reserve và giữ cả wal/shm/journal, kể cả file chưa tồn tại. Test đồng bộ đổi file fixture bằng hard link ở khoảng check/open và chiếm sidecar trước mở ghi; file bên ngoài kho fixture giữ nguyên.
2. Thêm unique index collation `WINDOWS_PATH` dùng StringComparer.OrdinalIgnoreCase, đăng ký cho connection probe/ghi và dùng khi so path. Hai tên Unicode `Đ`/`đ` không còn vượt UNIQUE cho location hoặc mapping. Không chỉ dựa vào NOCASE mặc định chỉ fold ASCII.
3. Manifest từ chối file–directory collision như `a` và `a\b.txt` ở cả hai cây; một destination dùng chung phải có ContentKey nhất quán. Test cả read và publish, vẫn cho phép nhiều source khác tên dùng chung đúng content.

Nhóm sửa + hồi quy migrate/reopen đạt **15/15**; toàn suite cuối đạt **269/269**. Không dispatch review lần hai; các sửa được xác nhận bằng RED→GREEN và suite cuối. Không tuyên bố reviewer đã đọc bản sau sửa.

## 2. Danh sách file tạo mới / sửa (đường dẫn tương đối).

Tính từ `SmartBackupMove/`:

| Trạng thái | File |
|---|---|
| Mới | `Directory.Packages.props` |
| Mới | `src/SmartBackupMove.Core/Models/OperationState.cs` |
| Mới | `src/SmartBackupMove.Core/Models/CatalogRecords.cs` |
| Mới | `src/SmartBackupMove.Core/Models/BackupManifest.cs` |
| Mới | `src/SmartBackupMove.Core/Planning/OperationStateMachine.cs` |
| Mới | `src/SmartBackupMove.Core/Abstractions/IBackupCatalog.cs` |
| Mới | `src/SmartBackupMove.Core/Abstractions/IOperationJournal.cs` |
| Sửa | `src/SmartBackupMove.Core/Planning/ConflictPolicy.cs` — tái sử dụng validator relative path và bổ sung tên device Windows |
| Mới | `src/SmartBackupMove.Infrastructure/Storage/BackupStoreSession.cs` |
| Mới | `src/SmartBackupMove.Infrastructure/Storage/ManifestStore.cs` |
| Mới | `src/SmartBackupMove.Infrastructure/Persistence/SqliteDatabase.cs` |
| Mới | `src/SmartBackupMove.Infrastructure/Persistence/CatalogSchema.cs` |
| Mới | `src/SmartBackupMove.Infrastructure/Persistence/SqliteBackupCatalog.cs` |
| Mới | `src/SmartBackupMove.Infrastructure/Persistence/SqliteOperationJournal.cs` |
| Sửa | `src/SmartBackupMove.Infrastructure/Windows/NativeMethods.cs` — exclusive directory, mutable metadata no-delete, writer lock nofollow |
| Sửa | `src/SmartBackupMove.Infrastructure/SmartBackupMove.Infrastructure.csproj` |
| Mới | `src/SmartBackupMove.Core/packages.lock.json` |
| Mới | `src/SmartBackupMove.Infrastructure/packages.lock.json` |
| Mới | `src/SmartBackupMove.WinForms/packages.lock.json` |
| Mới | `tests/SmartBackupMove.Core.Tests/OperationStateMachineTests.cs` |
| Mới | `tests/SmartBackupMove.IntegrationTests/BackupStoreTests.cs` |
| Mới | `tests/SmartBackupMove.IntegrationTests/CatalogRecoveryTests.cs` |
| Mới | `tests/SmartBackupMove.IntegrationTests/ManifestStoreTests.cs` |
| Sửa | `tests/SmartBackupMove.IntegrationTests/PlanningServiceTests.cs` — khẳng định dry-run không tạo kho |
| Sửa | `tests/SmartBackupMove.Core.Tests/SmartBackupMove.Core.Tests.csproj` |
| Sửa | `tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj` |
| Mới | `tests/SmartBackupMove.Core.Tests/packages.lock.json` |
| Mới | `tests/SmartBackupMove.IntegrationTests/packages.lock.json` |
| Sửa | `README.md` |
| Mới | `docs/DECISIONS.md`, `docs/P4_PLAN_VI.md`, `docs/reports/TASK_04_REPORT.md` |
| Mới | `docs/reports/P4_*.log`, `docs/reports/P4_SAFETY_REVIEW.json`, `docs/reports/TestResults/P4/*.trx`, `docs/reports/TestResults/P4_Final/*.trx` |

Không sửa mã UI, PlanningService hoặc FileScanner. Không có class placeholder Infrastructure/Class1.cs; vẫn đã xóa từ P2.

## 3. Lệnh đã chạy và kết quả THỰC TẾ.

Thư mục chạy: `SmartBackupMove`. SDK theo global.json: 10.0.401. Restore đầu trong sandbox gặp NU1301/SSL credential; chạy restore HTTPS ngoài sandbox sau đó thành công. Đây là lỗi môi trường, không tính là RED hành vi. Native test chạy với quyền tiến trình Windows cần để đọc metadata ancestor; không dùng dữ liệu người dùng.

### Dependency

```text
dotnet restore SmartBackupMove.sln
Restore thành công cả năm project.

dotnet restore SmartBackupMove.sln --locked-mode
Restore thành công cả năm project, không lỗi lock/dependency.
```

Log: `P4_RESTORE.log`, `P4_RESTORE_LOCKED.log`. Lockfile Infrastructure xác nhận Microsoft.Data.Sqlite/Core 11.0.1, SQLitePCLRaw 3.0.5, SQLite 3.53.4. Nguồn kiểm tra bản stable/framework: [NuGet Microsoft.Data.Sqlite 11.0.1](https://www.nuget.org/packages/Microsoft.Data.Sqlite/11.0.1). Không nâng version package test P1.

### TDD

Đều dùng `dotnet test <project> --no-restore --filter <nhóm tên test>` rồi giữ output qua Tee-Object trong docs/reports. Không lấy lỗi compile làm RED.

| Log | Nhóm test | Kết quả thực tế |
|---|---|---|
| `P4_RED_STATE.log` | OperationStateMachineTests | 16 fail/9 pass/0 skip; chưa có bảng chuyển đúng |
| `P4_GREEN_STATE.log` | Cùng nhóm | 25 pass/0 fail/0 skip |
| `P4_RED_STORE.log` | BackupStoreTests ban đầu | 3 fail/7 pass/0 skip; factory chưa tạo được kho/lock |
| `P4_RED_SESSION_ENTRY.log` | SessionCannotBeConstructedWithoutValidatedWriterLock | 1 fail đúng public constructor bỏ qua factory |
| `P4_GREEN_STORE.log` | Store sau sửa factory | 11 pass/0 fail/0 skip tại thời điểm chạy |
| `P4_RED_CATALOG.log` | CatalogRecoveryTests ban đầu | 7 fail/0 pass/0 skip; chưa có catalog/journal/migration/PRAGMA |
| `P4_GREEN_CATALOG.log` | Cùng nhóm ban đầu | 7 pass/0 fail/0 skip |
| `P4_RED_ACTION_BRANCH.log` | Action branch, journal fault, migration | 3 fail/2 pass/0 skip; action được đi nhầm nhánh |
| `P4_RED_MANIFEST.log` | ManifestStoreTests với skeleton API | 2 fail/62 pass/0 skip; chưa publish manifest |
| `P4_RED_MANIFEST_VALIDATION.log` | Parser đã đọc JSON nhưng chưa validator | 49 fail/15 pass/0 skip; traversal/schema/mapping chưa bị từ chối đúng |
| `P4_GREEN_MANIFEST.log` | Cùng nhóm | 64 pass/0 fail/0 skip |
| `P4_TEST_PRE_REVIEW.log` | Toàn solution trước review | Core 89 + Integration 166 pass; 0 fail/skip |
| `P4_RED_REVIEW.log` | Swap final handle, late sidecar, Unicode alias, inconsistent manifest | 13 fail/0 pass/0 skip, đúng ba lỗi review |
| `P4_GREEN_REVIEW.log` | Nhóm sửa review + migrate/reopen | 15 pass/0 fail/0 skip |

Test phụ thuộc filesystem đều sinh fixture có marker; attributes/ACL được khôi phục trong finally. Junction test dùng preflight và ghi Skip nếu không hỗ trợ; **suite cuối trên máy này không có skip**. Writer cross-process chạy một PowerShell con không cửa sổ để thử mở chính writer.lock của fixture, không chạy app.

### Build/test cuối

```text
dotnet build SmartBackupMove.sln -c Debug --no-restore
Build succeeded.
    0 Warning(s)
    0 Error(s)

dotnet test SmartBackupMove.sln --no-restore --logger "console;verbosity=minimal" --logger trx --results-directory docs/reports/TestResults/P4_Final
Passed! - Failed: 0, Passed: 89, Skipped: 0, Total: 89 - SmartBackupMove.Core.Tests.dll
Passed! - Failed: 0, Passed: 180, Skipped: 0, Total: 180 - SmartBackupMove.IntegrationTests.dll
```

**Tổng: 269 pass, 0 fail, 0 skip.** So với P3: thêm 25 Core và 99 Integration. Log cuối: `P4_BUILD.log`, `P4_TEST.log`; hai TRX cuối trong `TestResults/P4_Final`. Build includes WinForms, không tự chạy UI.

Xác nhận IntegrationTests:

```text
dotnet msbuild tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj -getProperty:TargetFramework,TargetPlatformIdentifier,TargetPlatformVersion
TargetFramework: net10.0-windows
TargetPlatformIdentifier: Windows
TargetPlatformVersion: 7.0
```

Log `P4_TARGET_FRAMEWORK.log`; DLL thực tế nằm ở `bin/Debug/net10.0-windows`. Test `IntegrationAssembly_TargetsNet10Windows` trong suite cuối kiểm cả framework .NETCoreApp v10.0 và platform Windows, không suy từ nhãn console `(net10.0)`.

Static scan `rg` lưu `P4_SAFETY_REVIEW.json`: không File.Delete/Directory.Delete, overwrite:true hay FileMode.Create trong product; chỉ có rename temp→final manifest với overwrite:false. Core không File/Directory/FileStream I/O; UI không .Wait()/.Result. Không reference session/catalog/journal/manifest writer trong PlanningService hoặc WinForms. Không còn Version trên PackageReference ở csproj.

## 4. Bảng các ca kiểm thử SPEC §16 (T01..T25) liên quan nhiệm vụ này.

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T01 | `BaiTapDifferentTrees_ReusesBytesVerifiedExistingFile` | Đạt hồi quy xem trước P3; chưa tạo mapping bền vững cho backup thật, thuộc P5 |
| T04 | `TwoNewSourcesSameBytes_HaveOneVerifiedPrimary`, `SharedContentManifest_PreservesEverySourceNameAndReopensIndependently` | Đạt dependency xem trước và manifest giữ đủ hai tên nguồn dùng chung nội dung; chưa chép dữ liệu |
| T05 | `MultipleLocationsWithSameContentKey_ArePersistedAcrossReopen` | Đạt nhiều location cùng key, không UNIQUE ContentKey, đọc lại được sau đóng/mở |
| T07 | `MissingCandidate_DoesNotAuthorizeCleanup`, `JournalWriteFailure_RollsBackIntentAndPreventsCallerSideEffect`, `ManifestWriteFailure_LeavesNoPublishedManifestOrCleanupPermission` | Đạt giữ trạng thái an toàn khi thiếu ứng viên/lỗi ghi; không có cleanup executor |
| T13 | `SameRoot_IsRejected`, `NestedRoots_AreRejected`, `UnicodeCaseAliases_CannotCreateConflictingLocationsOrMappings` | Đạt hồi quy root và alias Unicode path trong catalog |
| T14 | `StoreJunction_IsRejectedWithoutWritingTarget`, `DatabaseFileSwap_ValidatesTheRetainedHandle`, `LateSidecarHardLink_IsRejectedBeforeSqliteCanWrite` | Đạt junction/native hard link và điểm race được đồng bộ trong fixture; không ghi sang file nhận ngoài kho fixture |
| T16 | `IncompleteScan_BlocksExecution`, `UnreadableBranch_MakesScanIncomplete` | Đạt hồi quy scan thiếu/khóa kế hoạch; P4 không thêm đường thực thi |
| T18 | `CloudFlags_TakePriorityOverReparse_ForFilesAndDirectories`, `OfflineFile_IsNeverOpenedForHash` | Đạt hồi quy cloud P2/P3; không đổi classifier/scanner |
| T19 | `UntrustedManifest_RejectsUnsafeSourceAndDestinationPaths`, `UntrustedManifest_RejectsMissingRequiredFields`, `UntrustedManifest_RejectsInvalidRequiredValues`, `InvalidContentKeyOrMissingMappingField_IsRejected`, `InconsistentMappings_AreRejectedOnReadAndPublish` | Đạt từ chối traversal/rooted/device/schema/field/key/enum/null/trùng JSON/mapping mâu thuẫn trên read và publish tương ứng |
| T20 | `SharedContentManifest_PreservesEverySourceNameAndReopensIndependently` | Đạt phần chuẩn bị: manifest độc lập đủ mọi tên nguồn, key và actual destination. **Restore thật chưa chạy**, thuộc P8 |
| T24 | `SecondWriter_IsRejectedUntilFirstSessionCloses`, `WriterLock_ExcludesAnotherProcess` | Đạt cùng process và process khác; mở được lại sau dispose |
| T25 | `ScannerToPlanner_DryRunLeavesBothTreesUnchanged`, `DryRunScan_DoesNotChangeTrees` | Đạt path/size/hash/cấu trúc không đổi; thêm assertion không có .smartbackup ở cả hai cây |

Các ca riêng P4: `PragmasForeignKeysAndNonUniqueContentIndex_AreReallyEnabled` kiểm foreign-key extended error 787 và diagnostics FK=1/FULL=2/WAL; `HigherDatabaseVersion_IsRejectedWithoutChangingDatabaseBytes`; `MigrationFromV1_PreservesExistingRows`; `FailedTransaction_DoesNotLeaveLocationOrMappingOrAdvancedJournal`; `MappingToInvalidLocation_IsRejected`; `IntentIsCommittedBeforeCallerSideEffect_AndInvalidTransitionIsRejected`; `OperationAction_RejectsWrongExecutionBranch`; `UnknownStore_IsRejectedWithoutChangingAnyFiles`; `NewStore_OwnerContractMatchesScanner_AndReopensSameStore` đều đạt.

T06/T08–T12/T17/T21–T23 và các phần copy/recovery/Move chưa triển khai của các ID khác không được coi là hoàn thành bởi P4. Test hồi quy sẵn có trong suite vẫn chạy, nhưng nghiệm thu các chức năng tương ứng phải chờ P5–P9.

## 5. Những điểm lệch so với SPEC và lý do.

- Schema hiện tại là **v2**, v1 chứa các entity nền; v2 thêm index và ManifestDurable=0 để có migration tăng version thực sự và test bảo toàn dữ liệu. Owner.json vẫn **v1** đúng hợp đồng P2, không đổi scanner.
- Bổ sung DestinationRootId trên ContentLocations và OperationId trên SourceMappings để ràng buộc root/job/location/journal bằng transaction/trigger. Index đường dẫn dùng collation WINDOWS_PATH; NOCASE mặc định không đủ cho tên tiếng Việt. Source mappings bất biến, không sửa âm thầm chứng cứ cũ.
- Không nối catalog vào xem trước hoặc sao lưu theo yêu cầu người dùng. P4 chỉ là thư viện persistence gọi tường minh trong fixture; UI không có thao tác tạo kho. Coordinator/công bố manifest vào job thuộc P5.
- Core có toàn bảng chuyển trạng thái SPEC; journal P4 cố ý từ chối tự cấp MappingCommitted ngoài transaction catalog và các trạng thái cleanup cần bằng chứng/phiên xác minh tương lai. Không biến trạng thái journal thành quyền Move. Cleanup intent vẫn có model/schema/API fail closed khi chưa đủ điều kiện.
- Validator relative path có sẵn trong ConflictPolicy được mở public để tái sử dụng, bổ sung CONIN$/CONOUT$/CLOCK$ và COM/LPT số mũ Windows. Đây là sửa cần cho boundary manifest P4; toàn test planner cũ vẫn đạt.
- Reader manifest giới hạn 128 MiB/depth 32 và từ chối lỗi rõ khi vượt; SPEC chưa định giới hạn. Giữ temp dở khi lỗi thay vì tự xóa; xử lý recovery thuộc P7. Manifest path chỉ là metadata, chưa dùng để restore hoặc mở file dữ liệu.
- Microsoft.Data.Sqlite không có I/O async thật; dùng worker/gate thay vì chạy synchronous ADO.NET trên UI. File JSON dùng async + CancellationToken trên worker; commit/migration kiểm hủy trước commit. [Tài liệu chính thức](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/async).

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau.

- P5 phải nối coordinator: lập job/operations, xác minh bytes thực, commit mapping và công bố manifest/job status đúng thứ tự. Các trạng thái/ContentKey trong catalog chỉ là dữ liệu, không bằng chứng đủ để xóa hoặc Move. P4 chưa đặt cờ ManifestDurable=1.
- Reviewer để ngoài phạm vi coordinator/job finalization P5, token/quarantine P9 và phục hồi mất điện P7; giữ đúng thứ tự này vì làm trước sẽ vượt nhiệm vụ và thiếu kiểm chứng native. Không có finding Minor được hoãn.
- Đã kiểm native NTFS cục bộ với lease/writer lock/ACL/hard link/junction trên fixture. Chưa kiểm USB/network share/SMB, thiết bị hỏng, rút ổ, process kill giữa commit hay mất điện thật. Flush(true), FULL/WAL và rename không bảo đảm mọi lỗi phần cứng; recovery phải đối soát ở P7.
- SQLite cần truy cập đúng file native từ NuGet. Không dùng pooling để session đóng nhả file; caller async tương lai dùng await using và giữ phiên đến khi mọi task kết thúc. Khi hủy trong lệnh SQLite đồng bộ, có thể phải chờ lệnh/timeout ngắn kết thúc; không báo thành công hoặc tiếp tục side effect khi commit lỗi.
- Các sidecar được giữ trong phiên để tránh thay entry; file guard rỗng hoặc temp có thể còn sau lỗi/đóng phiên. Không tự xóa database, sidecar, staging hoặc source. Quy trình kiểm tra/đối soát file dở để P7.
- Công cụ SQLite ngoài ứng dụng muốn ghi dữ liệu path phải đăng ký collation WINDOWS_PATH tương đương; thiếu collation thì từ chối. Không sửa catalog bằng công cụ có luật so sánh khác. Trường hợp v1 có path Unicode mâu thuẫn sẽ fail migration, không tự gộp/xóa.
- Chưa benchmark 100k file/manifest rất lớn; giới hạn reader hiện được ghi rõ. Hiệu năng/đóng gói P10. Chưa mở UI trực quan theo P0; UI hiện không thay đổi trong P4.
- Không commit Git, không tự chạy Backup, không sao chép file dữ liệu thật, không bật Move hoặc dọn nguồn. P4 cần được người dùng/tech lead review trước P5.
