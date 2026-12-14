# Báo cáo P10 — Hoàn thiện UI, hiệu năng, đóng gói

## 1. Tóm tắt đã làm.

Planner dừng ở bản đích bytes-equal đầu tiên; các đường cùng ContentKey còn lại ghi riêng “Có thể trùng (chưa đối chiếu bytes)” trong model, UI, CSV và JSON. Không dùng chúng làm bằng chứng Backup/Move.

ReuseExisting gộp so bytes và SHA-256 cả hai stream thành một lượt, giữ kiểm identity trước/sau. Restore hash khi copy, mở lại staging rồi so bytes/hash kho–staging một lượt; giữ handle staging không chia sẻ ghi qua rename và kiểm identity cuối. Preview restore độc lập vẫn xác minh nội dung. Không đổi schema/owner.json hoặc điều kiện Move; vẫn dùng catalog/journal/manifest hiện có.

Restore báo staging dở, cho chọn rõ từng staging để dọn. Quyền dọn chỉ là object bằng chứng của cùng service/lần restore, kiểm root/file identity, ancestor, file thường một link, và xóa qua handle. Không tự xóa. Bằng chứng hết hạn khi bắt đầu restore khác hoặc đóng màn hình; không suy quyền dọn từ tên `.restore.tmp`.

Tách logic trạng thái nút khỏi Form và kiểm thử; đổi root/filter làm mất quyền dùng job cũ. MainForm và bảng preview/kết quả Restore dùng VirtualMode; tiến độ throttle 100 ms và bỏ callback của operation cũ. Bổ sung harness fixture tạm có marker, tài liệu hướng dẫn/checklist, script publish framework-dependent win-x64. Không mở UI hoặc thao tác dữ liệu thật.

## 2. Danh sách file tạo mới / sửa (đường dẫn tương đối).

- `docs/HUONG_DAN_SU_DUNG.md`
- `docs/KIEM_THU_THU_CONG_VI.md`
- `docs/P10_PLAN_VI.md`
- `docs/PERFORMANCE_VI.md`
- `docs/reports/TASK_10_REPORT.md`
- `README.md`
- `scripts/Publish-WinX64.ps1`
- `SmartBackupMove.sln`
- `src/SmartBackupMove.Core/Models/BackupPlan.cs`
- `src/SmartBackupMove.Core/Models/PlanningEvidence.cs`
- `src/SmartBackupMove.Core/Models/RestoreModels.cs`
- `src/SmartBackupMove.Core/Planning/BackupPlanner.cs`
- `src/SmartBackupMove.Core/Planning/UiAvailability.cs`
- `src/SmartBackupMove.Infrastructure/Backup/SafeCopyService.cs`
- `src/SmartBackupMove.Infrastructure/FileSystem/VerifiedByteComparison.cs`
- `src/SmartBackupMove.Infrastructure/Persistence/SqliteBackupCatalog.cs`
- `src/SmartBackupMove.Infrastructure/Planning/PlanningService.cs`
- `src/SmartBackupMove.Infrastructure/Reporting/PlanReportExporter.cs`
- `src/SmartBackupMove.Infrastructure/Restore/RestoreService.cs`
- `src/SmartBackupMove.WinForms/MainForm.cs`
- `src/SmartBackupMove.WinForms/MainForm.Designer.cs`
- `src/SmartBackupMove.WinForms/RestoreForm.cs`
- `tests/SmartBackupMove.Core.Tests/UiAvailabilityTests.cs`
- `tests/SmartBackupMove.IntegrationTests/CatalogMappingEfficiencyTests.cs`
- `tests/SmartBackupMove.IntegrationTests/P10ReadEfficiencyTests.cs`
- `tests/SmartBackupMove.IntegrationTests/PerformanceFixtureTests.cs`
- `tests/SmartBackupMove.IntegrationTests/PlanningServiceTests.cs`
- `tests/SmartBackupMove.IntegrationTests/RestorePerformanceCleanupTests.cs`
- `tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj`
- `tools/SmartBackupMove.Performance/packages.lock.json`
- `tools/SmartBackupMove.Performance/PerformanceFixture.cs`
- `tools/SmartBackupMove.Performance/Program.cs`
- `tools/SmartBackupMove.Performance/SmartBackupMove.Performance.csproj`

Không thêm dependency. CrashHost được thêm vào solution để build đúng configuration; hai truy vấn catalog giữ nguyên schema. Project benchmark không thuộc solution sản phẩm; IntegrationTests compile-link fixture để kiểm ranh giới dọn dữ liệu.

## 3. Lệnh đã chạy và kết quả THỰC TẾ.

Ngày thực hiện: 14/12/2026. Git bắt đầu sạch sau khi người dùng xử lý thay đổi cũ; HEAD ban đầu `83d2a1afbd4cd070b2d3d1c8497f6fbe08dcf8e9`.

TDD thực tế (log cục bộ tại `docs/reports/P10_*.log`, Git bỏ qua):

| Nhóm | RED hành vi trước cài đặt | GREEN đã chạy |
|---|---|---|
| Planning/read efficiency | 4 fail: so hết ứng viên, đọc lặp, thiếu kiểm hash/counter; không lỗi build | 9 pass cùng 5 ca restore; sau bổ sung mismatch/cancel và kỳ vọng candidate: nhóm dịch vụ 67 pass |
| Restore staging/reads | 4 fail: thiếu PendingStaging và hai lượt rewind; không lỗi build | 5 pass, gồm thêm replaced-root/cancel |
| UI availability | 7 fail, 1 pass; không lỗi build | 8 pass, 0 fail/skip |
| Fixture benchmark | 6 fail do generator chưa cài đặt/capacity; không lỗi build | 6 pass, 0 fail/skip |

Lượt full Debug đầu có Core 119 pass, Integration 350 pass/1 fail/0 skip: test cũ đếm bản trùng đã xác minh không còn đúng yêu cầu P10. Đã đổi kỳ vọng thành 0 verified-extra và 1 candidate chưa so bytes, tên test `DuplicateDestinations_ChoosesOrdinalAndReportsUncomparedCandidatesSeparately`; nhóm liên quan sau đó 67 pass/0 fail/skip. Không bỏ hoặc skip test an toàn.

Build Release solution cuối: 0 warning, 0 error (6,63 giây). `dotnet test SmartBackupMove.sln -c Release --no-build --logger "trx;LogFilePrefix=P10_FINAL" --verbosity normal`, với `SBM_TEST_SRC_ROOT=C:\SBM_Test_Src`, `SBM_TEST_DST_ROOT=D:\SBM_Test_Dst`:

```text
Core.Tests:        Total 119, Passed 119, Failed 0, Skipped 0
IntegrationTests: Total 370, Passed 370, Failed 0, Skipped 0
Toàn solution:    Total 489, Passed 489, Failed 0, Skipped 0
IntegrationTests.dll: bin/Release/net10.0-windows, .NETCoreApp v10.0
```

Integration 51,02 giây; toàn lệnh test 52,77 giây. Gồm vòng backup đầy đủ → restore → so path/bytes toàn cây, CrashHost kill → recovery manifest phần → restore phần đã commit, WAL/SHM readonly và native hai volume. MoveFeatures.MoveFeatureVerified vẫn true, không sửa gate.

Lượt Release đầu: 342 pass/28 fail/0 skip (Integration), vì CrashHost chưa nằm trong solution nên project reference được build Debug, test Release không tìm thấy host Release; lỗi WAL/manifest kéo theo. Đã thêm CrashHost vào solution/configuration, giữ nguyên test và logic recovery. Lượt cuối trên đã chạy thật các ca crash và đạt. Đây là sửa cấu hình build cần cho P10, không bỏ qua test.

Hai truy vấn catalog được tối ưu khi benchmark phát hiện chậm tăng dần: tìm baseline bằng index theo JobId/path và kiểm operation chưa commit bằng hai range seek. Không đổi schema/owner/state semantics. Test trước `CatalogMappingEfficiencyTests`: 17 total, 15 pass/2 fail đúng EXPLAIN index (0 lỗi build); sau sửa nhóm catalog/baseline/read 30 pass/0 fail/skip. Test bao gồm trạng thái hiện tại/tương lai, job thiếu operation, root/path khác, WINDOWS_PATH và latest fully durable job.

Build harness Release cuối cũng 0 warning/error. Lượt đo đầu ngắt ở khoảng 13.738 mapping, không coi hoàn tất; đã kiểm marker GUID/ràng buộc temp/no-reparse và dọn đúng fixture của lượt này. Lượt đo lại `dotnet tools/SmartBackupMove.Performance/bin/Release/net10.0-windows/SmartBackupMove.Performance.dll --files 100000 --distinct 100 --large-bytes 4294967296 --timeout-minutes 120 --output artifacts/performance/P10_100000_4GiB_FINAL.jsonl` exit 0. Thực tế 100.001 file/4.704.567.296 bytes nguồn, gồm file lớn thật 4 GiB. Scan nguồn 30,324 giây; plan 130,977 giây; Backup 867,132 giây; Recovery.Inspect 8,497 giây (0 item/lỗi); Restore 549,392 giây. Backup IsComplete=true, ManifestDurable=true; Restore IsComplete=true, AllSelectedFilesRestored=true, đủ 100.001 file/4.704.567.296 bytes. Đỉnh working set toàn tiến trình 1.166,31 MiB. Cấu hình máy, toàn bảng thời gian/bộ nhớ và hạn chế cache tại docs/PERFORMANCE_VI.md. Fixture tự dọn; Test-Path root cuối trả False. Không coi đây là thử hai thiết bị độc lập hoặc mất điện.

`./scripts/Publish-WinX64.ps1` cuối exit 0: artifacts/publish/win-x64-20261214T190311-d043a72eaba445c6baee415166e3c470. Framework-dependent, cần .NET Desktop Runtime 10 x64. Có EXE 162.816 bytes và e_sqlite3.dll 1.972.224 bytes; runtimeconfig yêu cầu Microsoft.NETCore.App/Microsoft.WindowsDesktop.App 10.0.0, không có coreclr.dll. Không mở EXE. Lượt publish đầu exit 0 nhưng kiểm locked restore phát hiện NU1004 vì RID trong lockfile; script đã thêm restore không RID sau publish. Chạy lại publish và `dotnet restore SmartBackupMove.sln --locked-mode` đều exit 0; ba lockfile sản phẩm trở về đúng nội dung trước publish, không đổi dependency. artifacts/, log, TestResults đã kiểm git check-ignore, không commit output build/fixture.

Kiểm chứng sau publish/locked restore: `dotnet build SmartBackupMove.sln -c Release --no-restore` đạt 0 warning/error (2,66 giây); `dotnet test SmartBackupMove.sln -c Release --no-build --logger "trx;LogFilePrefix=P10_AFTER_PUBLISH"` lại đạt Core 119 + Integration 370 = 489 pass, 0 fail/skip. Integration 57,553 giây; toàn lệnh 59,75 giây. Không sửa code dịch vụ sau lượt benchmark.

Rà độc lập chỉ đọc không phát hiện Critical/Important trong delta compare/hash, cleanup staging, UI virtual/generation hoặc hai query SQL; reviewer không chạy test. Số test ở đây là lệnh root thực chạy. Git bắt đầu sạch, nhánh main, remote trước commit khớp HEAD 83d2a1afbd4cd070b2d3d1c8497f6fbe08dcf8e9. Đã kiểm danh sách staged: 33 file code/test/docs/script, không có bí mật, dữ liệu thật, fixture hoặc output build. Không force/amend/rewrite.

Commit chức năng: **b696ca2e905940e085f1e5f43bdc884e60989856** — `P10: hoan thien UI, hieu nang, dong goi` (33 file, 1505 insertions, 172 deletions). `git push origin main` exit 0, output `83d2a1a..b696ca2 main -> main`, remote https://github.com/i-am-vietnam/PMSaoLuuDuLieu.git. Hash/kết quả push này được ghi bằng commit tài liệu tiếp sau và push origin main theo yêu cầu; hash commit tài liệu cuối trả trong câu trả lời, không tự chứa hash của chính nó.

| Test native hai volume | Chạy thật/skip | Kết quả |
|---|---|---|
| `CancellationBeforeRename_KeepsSourceAndConsumesToken` | Chạy thật | Đạt |
| `ChangedEvidence_NeverQuarantinesSource(scenario: "backup-mode")` | Chạy thật | Đạt |
| `ChangedEvidence_NeverQuarantinesSource(scenario: "edited-destination")` | Chạy thật | Đạt |
| `ChangedEvidence_NeverQuarantinesSource(scenario: "manifest-not-durable")` | Chạy thật | Đạt |
| `ChangedEvidence_NeverQuarantinesSource(scenario: "missing-destination")` | Chạy thật | Đạt |
| `ChangedEvidence_NeverQuarantinesSource(scenario: "pending-recovery")` | Chạy thật | Đạt |
| `ChangedEvidence_NeverQuarantinesSource(scenario: "stale-confirmation")` | Chạy thật | Đạt |
| `ChangedEvidence_NeverQuarantinesSource(scenario: "stale-index")` | Chạy thật | Đạt |
| `ChangedEvidence_NeverQuarantinesSource(scenario: "swapped-source")` | Chạy thật | Đạt |
| `FaultAfterRenameBeforeJournal_RecoveryOffersExplicitUndoWithoutOverwrite` | Chạy thật | Đạt |
| `InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource(scenario: "cancel")` | Chạy thật | Đạt |
| `InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource(scenario: "occupied")` | Chạy thật | Đạt |
| `LiveSession_RejectsCompetingWriterAndParentRenameOrJunctionReplacement` | Chạy thật | Đạt |
| `NativeMoveAndUndo_PreservesIdentityAndBothCopies` | Chạy thật | Đạt |

14/14 native hai volume đạt; không fail/skip. Sau test C:\SBM_Test_Src và D:\SBM_Test_Dst đều 0 entry. Fixture chỉ dọn child GUID có marker của nó.

## 4. Bảng các ca kiểm thử SPEC §16 (T01..T25) liên quan nhiệm vụ này.

Hồi quy P10 Release cuối: toàn bộ 489 test đạt, 0 fail/skip; bảng dưới chỉ rõ giới hạn từng loại bằng chứng. Không coi test mô phỏng là mất điện/rút ổ thật, hoặc tự động là kiểm UI thủ công.

| ID | Test đại diện trong mã | Trạng thái/phạm vi bằng chứng |
|---|---|---|
| T01 | `BaiTapDifferentTrees_ReusesBytesVerifiedExistingFile`; `FullRoundTrip_RecreatesEveryPathAndBytesIncludingSharedUnicodeAndEmptyFiles` | Đạt: trùng khác nhánh, mapping và round-trip |
| T02 | `DifferentNameAndExtension_ReusesExisting` | Đạt: nhận trùng theo nội dung |
| T03 | `SameSizeAndTimeDifferentBytes_HaveDifferentContentKeys`; `ExistingDifferentContent_OriginalBytesRemainAndNewVersionIsSeparate` | Đạt: bytes khác giữ riêng |
| T04 | `TwoNewSourcesSameBytes_HaveOneVerifiedPrimary`; `FailedPrimary_NeverAuthorizesDependentMapping` | Đạt: dependency an toàn, mappings đủ |
| T05 | `DuplicateDestinations_ChoosesOrdinalAndReportsUncomparedCandidatesSeparately`; `ManyDestinationCandidates_StopsAtFirstVerifiedCopy` | Đạt: chỉ chọn một bản đã đối chiếu, báo riêng ứng viên chưa so bytes |
| T06 | `SourceChangedAfterPlan_RequiresRescanAndNeverCommits`; `ChangedEvidence_NeverQuarantinesSource` | Đạt: nguồn đổi giữ nguyên; native hai volume review P9 |
| T07 | `ReuseCandidateChangedAfterPlan_IsNeverTrusted`; `ChangedEvidence_NeverQuarantinesSource` | Đạt: không tin candidate/cache cũ hoặc bản mất/sai |
| T08 | `ExternalEdit_IsConflictEvenWhenSourceNewer` | Đạt: conflict, không tự thay thế |
| T09 | `InjectedCopyFault_NeverCommitsAndKeepsSource` | Đạt fault injection; không phải thử hết đĩa vật lý |
| T10 | `WrongVolume_InspectionAndReconciliationDoNotWrite`; `DestinationVolumeChangesBeforeCommit_KeepsStagingAndDoesNotMap` | Đạt kiểm volume giả lập; rút ổ/đổi ký tự vật lý chưa chạy |
| T11 | `ProcessCrash_RestartInspectionIsReadOnlyAndFindsDurableState`; `CrashPartialRoundTrip_RestoresOnlyCommittedAndListsMissingPaths` | Đạt kill tiến trình con/đối soát; không phải mất điện thiết bị |
| T12 | `CancellationDuringCopy_IsCancelledWithoutMapping`; `CancellationBeforeRename_KeepsSourceAndConsumesToken` | Đạt hủy tự động; bấm Hủy/đóng UI thật chưa chạy |
| T13 | `SameRoot_IsRejected`; `NestedRoots_AreRejected`; `JunctionAlias_OfDestination_IsRejected` | Đạt native Windows |
| T14 | `Junction_IsNotFollowed`; `JunctionInsertedDuringCopy_NeverWritesOutsideRestoreRoot`; `LiveSession_RejectsCompetingWriterAndParentRenameOrJunctionReplacement` | Đạt junction/giữ cha; Move kiểm chặn tiền đề đổi cha, không suy ra mọi mount/race |
| T15 | `UnicodeAndPathLongerThan260Characters_AreBackedUp`; `EmptyFile_HasKnownContentKey` | Đạt Unicode/rỗng/backup long path |
| T16 | `UnreadableBranch_MakesScanIncomplete`; `IncompleteScan_BlocksExecution` | Đạt ACL deny thật và khóa plan thiếu |
| T17 | `HardLink_IsMarkedNotSupportedForMove`; `InvalidJobEvidence_IsRejectedBeforeQuarantineCreation` | Đạt hard link thật/policy/identity |
| T18 | `AlternateDataStream_IsMarkedNotSupportedForMove`; `CloudFlags_TakePriorityOverReparse_ForFilesAndDirectories` | Đạt ADS và fixture thuộc tính; EFS/provider cloud thật chưa chạy |
| T19 | `HostileManifest_IsRejectedBeforeCreatingRestoreRoot`; `UntrustedManifest_RejectsUnsafeSourceAndDestinationPaths` | Đạt reader từ chối traversal/đường không tin |
| T20 | `FullRoundTrip_RecreatesEveryPathAndBytesIncludingSharedUnicodeAndEmptyFiles`; `MissingOrCorruptMappedContent_FailsAndNeverSubstitutesSameNamedFile` | Đạt đủ mọi tên/bytes, không thay bản thiếu |
| T21 | `FaultAfterRenameBeforeJournal_RecoveryOffersExplicitUndoWithoutOverwrite`; `NativeMoveAndUndo_PreservesIdentityAndBothCopies` | Đạt native hai volume sau sửa P9; crash Move là hook exception |
| T22 | `UndoOccupiedOriginal_RefusesOverwriteAndAllowsExplicitAlternative`; `HandleRename_OccupiedTargetDoesNotReplace` | Đạt native no-replace và chọn tên khác |
| T23 | `ThreeUnchangedRuns_LinkMappingsWithoutAdditionalContent` | Đạt ba lượt không thêm nội dung |
| T24 | `SecondWriter_IsRejectedUntilFirstSessionCloses`; `WriterLock_ExcludesAnotherProcess` | Đạt một writer, gồm tiến trình khác |
| T25 | `ScannerToPlanner_DryRunLeavesBothTreesUnchanged`; `DryRunScan_DoesNotChangeTrees` | Đạt so cấu trúc và bytes trước/sau preview |

## 5. Những điểm lệch so với SPEC và lý do.

Người dùng cho phép chạy publish thực tế và commit/push trong phiên P10, thay quy tắc 10 P0 và hướng dẫn P10 chỉ tạo lệnh publish. Không tự cài runtime, dependency, mount/format ổ, mở app hoặc sửa dữ liệu thật.

Benchmark thêm đo Restore và Recovery.Inspect theo yêu cầu review, chạy cùng volume tạm, không phải đo hai thiết bị độc lập. Không dùng cache cũ cấp quyền dọn nguồn. Không tạo kho trạng thái bền vững song song cho staging cleanup; proof chỉ sống trong phiên restore.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau.

Checklist `docs/KIEM_THU_THU_CONG_VI.md` có kết quả mong đợi từng bước; toàn bộ thao tác bấm UI vẫn Chưa chạy theo P0 không tự mở app. Chưa thử EFS/provider cloud thật, rút ổ/mất điện vật lý, mọi mount point/firmware. Không hứa tốc độ cố định; xem cấu hình, cache và giới hạn số đo tại `docs/PERFORMANCE_VI.md`.

Staging ReadOnly hoặc quyền hệ thống thay đổi có thể không dọn được; trả lỗi và giữ file. Đóng màn hình hoặc restore lần khác làm mất proof dọn trong bộ nhớ; cần tự kiểm tra thay vì đoán ownership theo tên. Restore chưa bảo toàn ACL/ADS/EFS, hard link và thư mục rỗng ngoài manifest. Move vào quarantine chưa giải phóng dung lượng nguồn, không tự xóa quarantine.
