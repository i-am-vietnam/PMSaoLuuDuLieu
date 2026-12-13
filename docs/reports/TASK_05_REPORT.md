# Báo cáo Nhiệm vụ 5 — Sao lưu qua staging, xác minh và commit

## 1. Tóm tắt đã làm

Thực hiện P5 theo P0, SPEC §8 và §6.3; P1–P4 là nền đã được review. Không commit/branch/push/publish, không mở UI, không thử trên dữ liệu người dùng. Test chỉ dùng TemporaryWorkspace tự tạo, có marker và kiểm tra phạm vi trước khi dọn. Không thêm dependency, không đổi schema SQLite hoặc hợp đồng owner.json P4.

BackupExecutor chạy I/O trên worker, một luồng commit tuần tự, dùng chính BackupStoreSession, SqliteBackupCatalog, SqliteOperationJournal và ManifestStore P4. Không có cơ chế trạng thái bền vững khác hoặc API dọn nguồn. Plan lưu identity hai root của lần xem trước. Kiểm root/volume khi bắt đầu và sát mỗi commit, gồm cả mở lại đường dẫn hiện tại để phát hiện mapping volume thay đổi ngoài các handle đang giữ.

SafeCopyService thực hiện chuỗi §8 theo thứ tự:

| Bước | Thực hiện |
|---|---|
| 1 | Kiểm CancellationToken, identity nguồn/đích, volume và chain no-reparse; giữ root leases suốt job. |
| 2 | Mở nguồn chỉ đọc bằng native handle, FileShare.Read, không share Write/Delete; không lấy được phiên đọc ổn định thì BusyOrChanged. |
| 3 | Đối chiếu identity, length, LastWriteUtc từ handle với plan; khác thì NeedsRescan. Hash nguồn khác plan cũng yêu cầu quét lại, kể cả khi size/time bị giữ nguyên. |
| 4 | Commit journal CopyIntent trước CreateStaging; operation đã có OperationId, source, staging và tên đích dự kiến. |
| 5 | Tạo .smartbackup/staging/<OperationId>.tmp bằng CreateNew; kiểm file thường, một link, cùng volume đích. |
| 6 | Chép bằng buffer ArrayPool 1 MiB; SHA-256 tính trên bytes đọc nguồn, kiểm hủy giữa các buffer. |
| 7 | FlushAsync rồi Flush(true), đóng writer; mở lại staging bằng handle đọc và hash toàn bộ. |
| 8 | So ContentKey của bytes nguồn với plan và staging; lệch thì giữ staging, không mapping. |
| 9 | Kiểm lại roots/volume/chain, tạo và giữ lease từng thư mục cha cần thiết; commit final path vào journal trước rename. File.Move(..., overwrite:false); tên bị chiếm thì thử tên ConflictPolicy, giới hạn 10 lượt. |
| 10 | Mở lại final, kiểm identity chính là staging, length và hash toàn bộ; sau đó ghi FileCommitted. Handle đọc staging không share Write được giữ qua rename và final verification. |
| 11 | Transaction P4 ghi ContentLocation, SourceMapping và MappingCommitted. Chỉ khi transaction trả về mới có kết quả file thành công. |
| 12 | Thoát mọi scope handle file của ProcessAsync rồi executor mới phát tiến độ kết quả. Không có thao tác nguồn sau đó. |

Kiểm DriveInfo.AvailableFreeSpace và giới hạn FAT32 4 GiB - 1 trước copy. ReuseExisting đọc lại và so bytes toàn bộ với nguồn, hash cả hai trước mapping; không tin hash cache. ReusePlanned chỉ dùng location từ primary đã MappingCommitted, primary lỗi thì dependency Failed. Lỗi trước rename giữ staging; lỗi sau rename nhưng trước mapping là NeedsRecovery, giữ final để đối soát. Không tự xóa file dở.

Cuối job thành công: PublishAsync P4 (CreateNew, flush, rename không ghi đè) → ReadAsync validate → đối chiếu manifest với catalog/mappings/operations → transaction BackupVerified và Jobs.ManifestDurable=1. Lỗi công bố hoặc transaction cuối giữ ManifestDurable=0, job chưa hoàn tất; mapping đã commit vẫn được giữ. Manifest chẩn đoán job lỗi không cấp cờ hoàn tất.

UI bật Sao lưu qua BackupAvailability khi plan đầy đủ, current và Backup mode. Hộp Yes/No mặc định No hiển thị roots, số file mới, byte cần chép và giới hạn sao lưu cùng volume. Chỉ nhánh Yes mới gọi executor mở/tạo kho. Xem trước không mở persistence. Có tiến độ, Hủy, kết quả từng file; sau chạy vô hiệu plan, cần quét lại. Move, xác minh lại độc lập và Dọn nguồn vẫn khóa.

**Các lưu ý review P4:** executor dùng await using cho BackupStoreSession; Form không gọi Dispose đồng bộ. Test DisposeAsync_ReturnsToCallerWhileSessionGateIsBusy xác nhận caller nhận lại quyền điều khiển khi gate còn bận. ManifestDurable chỉ được đặt sau công bố và đọc lại hợp lệ. Owner vẫn SchemaVersion=1, StoreId GUID khác rỗng, CreatedUtc UTC, MachineName; không có writer song song với P4.

**Sửa trong review nội bộ P5:** review độc lập không có finding Critical/Important, phát hiện root cùng identity nhưng khác casing gây lỗi metadata. Thêm test RED, sau đó dùng lại record root đã được catalog chấp nhận khi identity, path OrdinalIgnoreCase, filesystem và capabilities đều khớp; manifest dùng cùng record đó. Thêm test RED cho volume giả lập đổi trước commit và bổ sung kiểm identity từ đường dẫn mới, trước cả tạo thư mục cha. Cuối cùng tách lỗi capacity/FAT32 khỏi tiền tố BusyOrChanged bằng test RED; BusyOrChanged chỉ áp dụng lúc đang mở nguồn.

## 2. Danh sách file tạo mới / sửa (đường dẫn tương đối)

Đường dẫn dưới đây tương đối với SmartBackupMove.

| Loại | File | Mục đích |
|---|---|---|
| Tạo | src/SmartBackupMove.Core/Models/BackupExecutionResult.cs | Kết quả file/job bất biến phục vụ caller/UI. |
| Tạo | src/SmartBackupMove.Core/Planning/BackupAvailability.cs | Điều kiện cho phép mở xác nhận Sao lưu. |
| Tạo | src/SmartBackupMove.Infrastructure/Backup/BackupExecutor.cs | Điều phối tuần tự, dependency, manifest và await using session. |
| Tạo | src/SmartBackupMove.Infrastructure/Backup/SafeCopyService.cs | Chuỗi 12 bước, reuse verification, lỗi/hủy. |
| Tạo | src/SmartBackupMove.Infrastructure/Backup/BackupRunContext.cs | Context trong bộ nhớ, root checks, tiến độ throttle. |
| Tạo | src/SmartBackupMove.Infrastructure/Backup/BackupFileIO.cs | I/O mặc định thật; seam nhỏ cho fault streams, capacity, rename và root identity. |
| Tạo | tests/SmartBackupMove.Core.Tests/BackupAvailabilityTests.cs | Hai test policy UI. |
| Tạo | tests/SmartBackupMove.IntegrationTests/SafeCopyTests.cs | 16 ca copy/reuse/error, gồm theories. |
| Tạo | tests/SmartBackupMove.IntegrationTests/BackupDurabilityTests.cs | 10 ca journal/mapping/manifest/root/dispose, gồm theories. |
| Tạo | tests/SmartBackupMove.IntegrationTests/BackupLargeFileTests.cs | Một ca I/O thật 1 GiB và managed memory. |
| Tạo | docs/P5_PLAN_VI.md | Kế hoạch/checklist P5. |
| Tạo | docs/reports/TASK_05_REPORT.md | Báo cáo này. |
| Sửa | src/SmartBackupMove.Core/Models/BackupPlan.cs | Identity root từ lượt quét. |
| Sửa | src/SmartBackupMove.Core/Models/CatalogRecords.cs | Đọc cờ ManifestDurable trong CatalogJob. |
| Sửa | src/SmartBackupMove.Core/Planning/BackupPlanner.cs | Mang identity root vào plan. |
| Sửa | src/SmartBackupMove.Infrastructure/Persistence/SqliteDatabase.cs | Cho catalog dùng chính session đang giữ. |
| Sửa | src/SmartBackupMove.Infrastructure/Persistence/SqliteOperationJournal.cs | SetFinalPathAsync có transaction/state guard trước rename. |
| Sửa | src/SmartBackupMove.Infrastructure/Persistence/SqliteBackupCatalog.cs | MarkJobIncompleteAsync, PublishJobManifestAsync và đọc ManifestDurable. |
| Sửa | src/SmartBackupMove.Infrastructure/Windows/NativeMethods.cs | OpenCommitRead share Read/Delete, không Write, nofollow/no-recall. |
| Sửa | src/SmartBackupMove.WinForms/MainForm.cs | Xác nhận, thực thi, tiến độ, kết quả, invalidation. |
| Sửa | src/SmartBackupMove.WinForms/MainForm.Designer.cs | Nối nút Sao lưu, cập nhật trạng thái P5. |
| Sửa | README.md; docs/DECISIONS.md | Hướng dẫn và giới hạn P5. |

Chứng cứ sinh thêm: docs/reports/P5_*.log và docs/reports/TestResults/P5_Final/*.trx. Không sửa package version/lockfile, CatalogSchema, owner contract hoặc nội dung SPEC. Infrastructure/Class1.cs đã được bỏ từ giai đoạn trước, không tạo lại.

## 3. Lệnh đã chạy và kết quả THỰC TẾ

Thư mục chạy: C:\Users\HUYNH HAU\source\PMSaoLuDuLieu\SmartBackupMove. SDK 10.0.401 hiện có; không cài thêm phần mềm. Các lệnh native test chạy ngoài sandbox sau approval tự động vì sandbox hạn chế metadata chain thư mục cha. Chỉ fixture tự sinh được đọc/ghi.

```powershell
dotnet build SmartBackupMove.sln -c Debug --no-restore
```

Kết quả cuối, exit 0, P5_BUILD.log:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Time Elapsed 00:00:01.87
```

```powershell
dotnet test SmartBackupMove.sln --no-restore --logger trx --results-directory docs\reports\TestResults\P5_Final --verbosity minimal
```

Kết quả cuối sau mọi sửa code, exit 0, P5_TEST.log:

```text
Passed! - Failed: 0, Passed: 91, Skipped: 0, Total: 91 - SmartBackupMove.Core.Tests.dll
Passed! - Failed: 0, Passed: 207, Skipped: 0, Total: 207 - SmartBackupMove.IntegrationTests.dll
```

Tổng **298 pass / 0 fail / 0 skip**; P5 thêm 29 ca so với 269 ca P4. Core 91, Integration 207. Integration toàn suite khoảng 19 giây trong lượt cuối. TRX cuối: HUYNH_HAU_DESKTOP-4968L2S_2026-12-12_21_03_21_net10.0.trx và ...21_03_22_net10.0.trx. Tên logger hiển thị net10.0 là runtime của test, không phải bằng chứng project bỏ Windows target.

```powershell
dotnet msbuild tests\SmartBackupMove.IntegrationTests\SmartBackupMove.IntegrationTests.csproj -getProperty:TargetFramework
```

Output **net10.0-windows**, lưu P5_TARGET_FRAMEWORK.log. Build/test chạy assembly dưới bin/Debug/net10.0-windows. IntegrationAssembly_TargetsNet10Windows cũng pass, kiểm cả TargetFrameworkAttribute và TargetPlatformAttribute thật.

Các vòng RED/GREEN đã chạy trước sửa hành vi tương ứng:

| Lệnh test/filter với --no-restore --verbosity minimal | RED thực tế | GREEN thực tế |
|---|---|---|
| Core.Tests, BackupAvailabilityTests | 1 fail, 1 pass; P5_RED_AVAILABILITY.log | 2 pass trong suite cuối. |
| IntegrationTests, SafeCopyTests | 16 fail hành vi, 0 pass; P5_RED_COPY.log | 16 pass; P5_GREEN_COPY.log. |
| IntegrationTests, BackupDurabilityTests | 3 fail, 5 pass; P5_RED_DURABILITY.log | 24 pass khi chạy cùng SafeCopyTests; P5_GREEN_DURABILITY.log. |
| DestinationVolumeChangesBeforeCommit hoặc SecondRunWithDifferentRootCasing | 2 fail đúng hành vi: MappingCommitted thay vì NeedsRescan, và RootId metadata khác; P5_RED_REVIEW.log | 26 pass khi chạy SafeCopyTests + BackupDurabilityTests; P5_GREEN_REVIEW.log. |
| InjectedCopyFault | 2 fail (space/fat32 bị gắn BusyOrChanged), 3 pass; P5_RED_CAPACITY_MESSAGE.log | Cả 5 ca pass trong lượt toàn suite cuối. |

Các lỗi biên dịch trung gian được sửa trước khi đánh giá hành vi; không tính lỗi build là RED. Lượt trước review 296 pass chỉ là chứng cứ trung gian, số bàn giao là 298 từ lượt cuối.

**Phân biệt fault giả lập và I/O thật:** mọi integration test vẫn dùng filesystem, SQLite, hash và byte comparer thật trên fixture; bảng dưới chỉ rõ phần được chèn lỗi.

| Test | Phần giả lập / phần thật |
|---|---|
| NewFile_CompletesDurableManifestAndMapping_WithoutChangingSource | I/O thật, SHA nguồn trước/sau, bytes đích, SQLite mở lại, manifest đọc lại và flag thật. |
| ExistingDifferentContent_OriginalBytesRemainAndNewVersionIsSeparate | Hai nội dung thật; xác nhận bản cũ không bị sửa và bản mới riêng. |
| SourceChangedAfterPlan_RequiresRescanAndNeverCommits (2 ca) | Sửa fixture thật sau plan; ca thứ hai giữ size/time nhưng bytes khác. |
| SourceOpenForWriting_IsBusyOrChangedAndIsKept | Writer handle thật với FileShare.Read, kiểm sharing violation thật. |
| InjectedCopyFault_NeverCommitsAndKeepsSource (5 ca) | Stream decorator ném lỗi read/write hoặc lật một bit staging; capacity giả 0 hoặc FAT32. Ca FAT32 giả length > uint.MaxValue trong plan, không tạo file 4 GiB hay format ổ. Những phần còn lại là I/O/SQLite/hash thật. |
| OccupiedFinalName_RetriesVersionWithoutOverwritingWinner | Hook tạo file khác thật ngay trước lần rename đầu; File.Move(false) thật bị từ chối, thử phiên bản khác. Không chạy process cạnh tranh ngẫu nhiên. |
| CancellationDuringCopy_IsCancelledWithoutMapping | Stream đọc thật gọi Cancel sau buffer đầu; journal và staging thật. |
| ReuseCandidateChangedAfterPlan_IsNeverTrusted | Candidate thật bị đổi bytes sau plan trong khi giữ timestamp; cached key không được tin. |
| FailedPrimary_NeverAuthorizesDependentMapping | Chèn lỗi write của primary; dependency và trạng thái SQLite thật. |
| SecondRunWithFreshPlan_CreatesZeroNewFilesAndKeepsAllMappings | Hai lượt quét/backup thật, tổng bốn mappings dùng một location; lượt hai không tạo file nội dung mới. |
| UnicodeAndPathLongerThan260Characters_AreBackedUp | File/tên tiếng Việt và đường dẫn >260 thật, kiểm bytes đích. |
| ManifestFailure_JobRemainsIncompleteAndDurabilityFlagIsZero (2 ca) | Chèn directory vào tên manifest cuối để gây lỗi công bố thật; hoặc SQL trigger RAISE khi đặt ManifestDurable=1. Không mock ManifestStore. Flag vẫn 0, job NeedsRecovery, mapping trước đó được giữ. |
| SqliteFault_NeverReportsUncommittedMappingAsSuccess (2 ca) | SQL trigger RAISE tại CopyIntent hoặc insert SourceMappings; rollback và kiểm mapping thật. Lỗi journal không tạo staging; lỗi mapping sau rename giữ final, NeedsRecovery. |
| CopyIntentAndFinalPathAreCommittedBeforeFilesystemEffects | Hook quan sát bằng connection SQLite khác: CopyIntent trước CreateStaging, StagingVerified/final path trước rename; không thay state store. |
| FinalWriteAttemptAfterRename_IsBlockedAndRecordedForRecovery | Hook thử ghi bytes final sau rename thật; handle không share Write chặn ghi. Rename đã xảy ra nhưng hook báo lỗi → NeedsRecovery, không mapping. Đây là thử ghi bị chặn, không phải mô phỏng bit rot phần cứng. |
| WrongDestinationVolumeBeforeStart_DoesNotCreateStore | Giả identity volume trong plan; kiểm không tạo .smartbackup. |
| DestinationVolumeChangesBeforeCommit_KeepsStagingAndDoesNotMap | Đọc identity thật rồi hook trả volume khác khi staging đã tồn tại; không rút ổ/đổi drive letter hệ thống thật. Không final/mapping, giữ staging. |
| SecondRunWithDifferentRootCasing_UsesAcceptedCatalogRoots | Hai lượt I/O thật, đổi casing chuỗi root lượt hai; manifest khớp record root catalog. |
| DisposeAsync_ReturnsToCallerWhileSessionGateIsBusy | Session/gate thật; TaskCompletionSource chủ động giữ/nhả gate để kiểm DisposeAsync không chặn caller. |
| OneGiBFile_RealBackupKeepsManagedMemoryBounded | File thật 1.073.741.824 byte tự sinh (bytes 0), quét/copy/hash staging/hash final thật, kiểm SHA nguồn trước/sau và đích. Không dùng stream giả kích thước. |

Output ca 1 GiB trong TRX cuối:

```text
RealFileBytes=1073741824; ManagedBaselineBytes=8473784; ManagedPeakBytes=9394128; ManagedGrowthBytes=920344; BoundBytes=67108864
```

Tăng managed memory lấy mẫu 920.344 byte (~0,88 MiB), dưới bound 64 MiB. Đây là GC.GetTotalMemory lấy mẫu trong callback tiến độ và khi kết thúc, sau baseline lúc plan đã có; không đo peak working set toàn process/native/OS cache và không phải benchmark P10. Buffer code cố định 1 MiB.

Rà mã thực tế với rg cho File.Delete, Directory.Delete, FileMode.Create, overwrite:true, File.Move, Wait/Result, ReadAllBytes và catch rỗng (P5_SAFETY_SCAN.log): không có delete/overwrite/Create/ReadAllBytes/catch rỗng trong src. Chỉ hai File.Move overwrite:false (manifest P4 và dữ liệu P5). gate.Wait trong BackupStoreSession P4 là đồng bộ nội bộ; nhánh UI mới dùng await using trên worker. Các match file.Result là property record CommittedBackupFile, không phải Task.Result. Rà persistence references trong Planning/FileSystem/WinForms không có đường gọi mở kho của dry-run. Chỉ fixture TemporaryWorkspace có recursive delete sau kiểm marker và absolute boundary; không có delete nguồn trong sản phẩm. Không mở UI tự động.

## 4. Bảng các ca kiểm thử SPEC §16 liên quan nhiệm vụ này

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T01 | SecondRunWithFreshPlan_CreatesZeroNewFilesAndKeepsAllMappings; BaiTapDifferentTrees_ReusesBytesVerifiedExistingFile | Đạt: đối chiếu bytes thật, mapping đủ, không thêm nội dung. |
| T02 | DifferentNameAndExtension_ReusesExisting | Đạt, hồi quy P3 trong suite cuối. |
| T03 | ExistingDifferentContent_OriginalBytesRemainAndNewVersionIsSeparate; SourceChangedAfterPlan_RequiresRescanAndNeverCommits(true) | Đạt phần P5: bytes khác giữ riêng, không tin size/time. Baseline đầy đủ để P6. |
| T04 | SecondRunWithFreshPlan_CreatesZeroNewFilesAndKeepsAllMappings; FailedPrimary_NeverAuthorizesDependentMapping | Đạt: một bản mới/hai mappings; primary lỗi không cấp mapping phụ thuộc. |
| T05 | DuplicateDestinations_ChoosesOrdinalAndReportsExtraCopies | Đạt hồi quy planner P3; executor không có API xóa bản đích trùng. |
| T06 | SourceChangedAfterPlan_RequiresRescanAndNeverCommits (2 ca); SourceOpenForWriting_IsBusyOrChangedAndIsKept | Đạt phần Backup P5; Move vẫn khóa. |
| T07 | ReuseCandidateChangedAfterPlan_IsNeverTrusted; HashEqualButBytesDifferent_IsNotReused; MissingCandidate_DoesNotAuthorizeCleanup | Đạt không tin candidate/cache và giữ nguồn. Đối soát/baseline chi tiết P6/P7, Move P9 chưa làm. |
| T09 | InjectedCopyFault_NeverCommitsAndKeepsSource (5 ca); SqliteFault_NeverReportsUncommittedMappingAsSuccess | Đạt fault giả lập, I/O/SQLite thật; không commit giả, nguồn nguyên. |
| T10 | WrongDestinationVolumeBeforeStart_DoesNotCreateStore; DestinationVolumeChangesBeforeCommit_KeepsStagingAndDoesNotMap | Đạt kiểm identity trước mở kho và trước commit bằng giả lập. Chưa rút ổ/đổi ký tự ổ thật; recovery đầy đủ P7. |
| T12 | CancellationDuringCopy_IsCancelledWithoutMapping | Đạt hủy trong copy, không mapping/dọn nguồn. Crash/restart và các điểm hủy đầy đủ để P7/P9. |
| T13 | SameRoot_IsRejected; NestedRoots_AreRejected; JunctionAlias_OfDestination_IsRejected | Đạt hồi quy native P2; executor gọi lại PathGuard và root checks. |
| T14 | Junction_IsNotFollowed; AncestorReplacement_CannotRedirectScanOutsideSelectedRoot; StoreJunction_IsRejectedWithoutWritingTarget | Đạt các fixture native hồi quy. Kiểm cha qua DirectoryReadLease trong copy đã rà mã; chưa diễn tập mọi race đổi cha giữa copy, Restore/Move thuộc P8/P9. |
| T15 | UnicodeAndPathLongerThan260Characters_AreBackedUp; UnicodeFile_PreservesNameHashAndIdentity; các test file rỗng hiện có | Đạt I/O thật, đường dẫn >260 và Unicode. |
| T16 | UnreadableBranch_MakesScanIncomplete; IncompleteScan_BlocksExecution; IncompleteStaleBusyOrMovePlan_DoesNotAllowBackup | Đạt: scan thiếu không được xác nhận Backup. |
| T18 | CloudFlags_TakePriorityOverReparse_ForFilesAndDirectories; OfflineEntry_HasSeparateCloudExclusionAndIncompleteScan | Đạt hồi quy P3; attribute giả lập được ghi rõ trong báo cáo P3. Không cloud provider thật. |
| T19 | UntrustedManifest_RejectsUnsafeSourceAndDestinationPaths; UntrustedManifest_RejectsMissingRequiredFields; ManifestFailure_JobRemainsIncompleteAndDurabilityFlagIsZero | Đạt reader P4 và durability/failure P5; manifest lỗi không hoàn tất job. |
| T23 | SecondRunWithFreshPlan_CreatesZeroNewFilesAndKeepsAllMappings; SecondRunWithDifferentRootCasing_UsesAcceptedCatalogRoots | Đạt hai lượt thật, lượt hai 0 file mới. Ba lượt/baseline để P6. |
| T24 | SecondWriter_IsRejectedUntilFirstSessionCloses; WriterLock_ExcludesAnotherProcess | Đạt lock native thật của P4 được chạy lại. P5 giữ cùng session/writer.lock suốt job. |
| T25 | ScannerToPlanner_DryRunLeavesBothTreesUnchanged; DryRunScan_DoesNotChangeTrees | Đạt: before/after tree và bytes nguyên, không .smartbackup. Nhánh xác nhận UI đã rà code, chưa mở UI. |

T08, T11, T17 phần Move, T20, T21, T22 không được tuyên bố hoàn tất bởi P5: lần lượt thuộc baseline P6, recovery P7, Move P9 và Restore P8. Những test policy/scanner cũ vẫn nằm trong 298 test hồi quy, không thay thế kiểm chứng tính năng tương lai.

## 5. Những điểm lệch so với SPEC và lý do

- SPEC §6.3 mô tả có thể vô hiệu candidate rồi tìm tiếp/copy mới. Trong executor P5, candidate mất/khác bytes/khác catalog trả NeedsRescan, giữ nguồn, không tự tăng số file/byte ngoài kế hoạch đã xác nhận. Tìm ứng viên khác ở lần xem trước P3 vẫn có; baseline/location invalidation đầy đủ để P6/P7. Đây là lựa chọn dừng an toàn, không tự báo file thành công.
- Khả năng chèn lỗi dùng class BackupFileIO nhỏ với virtual methods và stream decorator, thay vì thêm IFileSystem hoặc dependency. Trạng thái vẫn chỉ ở catalog/journal/manifest P4.
- Lỗi giữ staging/final chưa hoàn tất, không tự cleanup; P5 cho phép giữ staging. Resume/restart/Inspect chưa được làm trước P7.
- Bộ test 1 GiB là kiểm chứng tích hợp bổ sung sau khi luồng copy đã GREEN; không có log RED riêng cho ca này và không dùng nó làm bằng chứng TDD. Các nhóm hành vi copy, durability, policy UI và các sửa review/thông báo có RED hành vi được lưu như mục 3. Đây là thiếu sót quy trình so với yêu cầu test trước cho mọi ca; không ghi kết quả chưa chạy thành pass.
- Không có thay đổi ngoài P5 cần cho build. Các sửa Core plan/journal/catalog/native/UI là các điểm nối bắt buộc của P5. Không đổi package/schema/owner hoặc cài đặt P6–P10.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau

- Chưa chạy UI trực quan theo P0; người dùng tự mở. Test policy kiểm điều kiện bật nút, rà code xác nhận Yes mới mở kho, async progress/cancel và await using; không coi đó là UI automation.
- P5 mới là phần 2 của mốc C. P7 phải đối soát staging/final/job dở sau restart và khóa job mới khi còn recovery chưa xử lý. Hiện chưa có Inspect/resume hay hướng dẫn thao tác recovery trên UI; không tự nhận file mồ côi làm bằng chứng an toàn.
- P6 bổ sung baseline theo root/path, PreviousMappingId và xử lý file đích bị sửa ngoài. P5 từ chối reuse location không khớp, không sửa bytes bản cũ.
- P8 phải có vòng backup→restore đầy đủ; P9 phải có chứng cứ native trên hai volume NTFS trước khi mở Move. P5 không có cleanup token/quarantine; ManifestDurable không tự cấp CleanupEligible.
- Chưa thử rút ổ, đổi drive letter, mất điện thật, FAT32 thật, EFS thật hay cloud provider thật. Fault test không thay thế thử nghiệm phần cứng. Flush/rename/SQLite không phải giao dịch nguyên tử chung và không bảo đảm chống mọi lỗi thiết bị.
- Nguồn chỉ đọc, không sửa hoặc xóa. Metadata phục hồi đầy đủ, ADS/EFS/hardlink và các file đặc biệt vẫn theo giới hạn MVP; không cam kết bảo toàn toàn bộ metadata ngoài luồng dữ liệu chính.
- Ca 1 GiB dùng file bytes 0, đo managed memory lấy mẫu; chưa benchmark 100.000 file, working set/native memory hoặc dữ liệu ≥4 GiB thật. Công việc hiệu năng/đóng gói để P10. Manifest reader P4 vẫn giới hạn 128 MiB/depth32.
- Không thay thiết lập Git, không commit hoặc publish. Cần review P5 theo quy trình của dự án trước khi chuyển P6.
