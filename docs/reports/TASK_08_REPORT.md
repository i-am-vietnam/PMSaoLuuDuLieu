# Báo cáo Nhiệm vụ 8 — Khôi phục từ manifest

## 1. Tóm tắt đã làm

Thực hiện P0/P8, SPEC §12 và các bổ sung review P7. P1–P7 được người dùng xác nhận review đạt. Đã đọc prompt, SPEC, AGENTS.md, SAFETY_RULES_VI.md, báo cáo P7 và kiến trúc hiện có. Không làm Move/P9, không mở UI, không thao tác dữ liệu thật; mọi I/O thử nghiệm dùng TemporaryWorkspace có marker, giới hạn đường dẫn và cleanup sở hữu. Không thêm dependency, không đổi owner.json hoặc schema DB v3. Git tuân theo ngoại lệ rõ ràng của yêu cầu phiên này, không theo điều cấm commit chung của P0.

**Service và xem trước.** RestoreRequest nhận đường manifest, root phục hồi riêng, tùy chọn JobId và file/cây con. RestoreService.PreviewAsync đọc/validate manifest bằng ManifestStore, kiểm root/volume, ranh giới và no-reparse, liệt kê số file/byte, bản đích thiếu/khác hash, tên bị chiếm. Preview không tạo root hay sửa kho. Root không trống vẫn có bảng xung đột nhưng CanRestore=false. Bộ lọc dùng đường dẫn tương đối có ranh giới thành phần, không phân biệt hoa thường và chuẩn hóa slash.

**Khôi phục.** Root phải mới hoặc trống, tách khỏi SourceRoot cũ và DestinationRoot kho. Root mới cần thư mục cha tồn tại. Nguồn cũ có thể đã mất; không đọc nội dung nguồn để thay thế bản sao. Mỗi mapping mở đúng DestinationRelativePath bằng handle regular/no-reparse ổn định, đọc toàn hash bằng ContentKey; thiếu/khác không dùng file cùng tên ở nơi khác. Mỗi tên nguồn tạo file riêng, kể cả nhiều mapping dùng chung nội dung.

File nhận đi qua staging GUID CreateNew ngay trong restore root, buffer 1 MiB, flush xuống thiết bị, áp metadata trên chính handle sở hữu, đóng writer rồi mở lại/hash và so bytes với bản đích đang giữ. Rename không overwrite, kiểm identity/hash final trước báo Restored. Dung lượng kiểm trước staging; giới hạn FAT32 được kiểm trước chép. Mỗi mapping có Restored/Failed/Cancelled và lỗi cụ thể; lỗi bất ngờ gồm tên loại exception, không báo thành công. Hủy/lỗi giữ staging/final dở, không tự xóa nguồn/kho hoặc rollback bằng xóa file.

Root leaf sau CreateNew và từng thư mục cha nhận đều được kiểm identity nguồn/kho dưới lease trước ghi/rename. Test race thực đã phát hiện nguồn có thể được đổi tên vào root mới hoặc nhánh con giữa các bước; đã viết RED, sửa và xác nhận nguồn không đổi. Lease no-reparse giữ root/parent qua commit, không chỉ so prefix một lần.

**Đọc cả schema 1 và schema 2, nhận diện partial.** ManifestStore.ReadFileAsync dùng chung deserialize/validate chặt của reader P4: schema, required fields, property trùng, ContentKey, UTC, traversal/rooted/device/ADS, mapping trùng/collision và giới hạn 128 MiB/depth 32. Reader này không cần BackupStoreSession ghi. Manifest phần luôn hiện **khôi phục từ job chưa đầy đủ** trong preview, kết quả và UI. AllSelectedFilesRestored chỉ nói các mapping được chọn đã phục hồi; IsComplete=false cho partial hoặc khi chỉ chọn một phần cây.

P8 bổ sung trường tùy chọn OmittedSourceRelativePaths cho schema2, được RecoveryService ghi khi công bố partial: toàn bộ đường operations/mappings trừ các mapping thực xuất, kể cả location đã bị loại do mất/đổi. Trường được validate không traversal/rooted/lặp/giao mapping. Vì có mapping thì vòng ghi mọi Planned operation đã xong trước khi bắt đầu copy, danh sách operations đầy đủ cho job partial qua luồng hiện tại. Manifest mới tự chứa danh sách thiếu; test đã bỏ catalog trước restore mà vẫn liệt kê second.txt đúng. Manifest/schema/owner cũ không bị viết lại.

Với schema2 cũ không có trường này, thử lấy danh sách từ snapshot catalog cùng JobId/PlanDigest/SourceRootId. Catalog không dùng được thì OmittedPathsKnown=false, cảnh báo **danh sách chưa xác định**, vẫn chỉ restore các mapping hiện có và tuyệt đối không trình bày như toàn bộ. Không quét nguồn hiện tại để đoán các đường chưa sao lưu.

**Kho chỉ đọc.** Restore không mở session ghi, không tạo/sửa `.smartbackup`, không lấy writer lock độc quyền hoặc checkpoint WAL gốc. Advisory catalog chỉ đọc để cảnh báo job/location pending khi không có WAL; catalog bận/mất/hỏng không là điều kiện bắt buộc. Có WAL hoặc journal còn dữ liệu thì báo cần đối soát và restore bằng manifest/hash, không mở ghi catalog. Legacy partial cần danh sách thiếu có thể dùng snapshot DB+WAL scratch P7 ở thư mục temp riêng: chỉ bản scratch được SQLite dựng index/kiểm tra, DB/WAL/SHM gốc không đổi. Reader advisory có thể mở reader trên writer.lock hiện có theo cơ chế P7; không tạo/sửa lock, không yêu cầu lấy được reader để restore. Test writer đang giữ độc quyền vẫn restore đạt từ manifest.

**Metadata/UI.** Khôi phục LastWriteUtc và Archive/Hidden/ReadOnly/NotContentIndexed khi hỗ trợ; lỗi/giới hạn metadata có cảnh báo riêng. Không hứa ACL, ADS, EFS, hardlink layout hoặc thời gian tạo/truy cập. Form Khôi phục có chọn manifest/root, lọc file/cây con, xem trước, xác nhận mặc định Không, tiến độ và kết quả từng file/danh sách thiếu. Đổi input làm preview hết hiệu lực. FormClosing hủy rồi Close sau khi task xong; không Wait/Result trên UI. Agent không mở cửa sổ ứng dụng.

## 2. Danh sách file tạo mới / sửa

Đường dẫn tương đối với `SmartBackupMove/`.

**Tạo mới:**

```text
src/SmartBackupMove.Core/Models/RestoreModels.cs
src/SmartBackupMove.Infrastructure/Restore/RestoreService.cs
src/SmartBackupMove.WinForms/RestoreForm.cs
tests/SmartBackupMove.IntegrationTests/RestoreTests.cs
tests/SmartBackupMove.IntegrationTests/RestoreSafetyTests.cs
docs/P8_PLAN_VI.md
docs/reports/TASK_08_REPORT.md
```

**Sửa:**

```text
src/SmartBackupMove.Core/Models/BackupManifest.cs
src/SmartBackupMove.Infrastructure/Storage/ManifestStore.cs
src/SmartBackupMove.Infrastructure/Recovery/RecoveryService.Actions.cs
src/SmartBackupMove.WinForms/MainForm.cs
src/SmartBackupMove.WinForms/MainForm.Designer.cs
README.md
docs/DECISIONS.md
```

Log `docs/reports/P8_*.log` và TRX trong TestResults giữ local theo .gitignore. `.gitignore` được sửa **trước commit baseline P1–P7**, không tính là sửa mã P8: Backup*/ của template đã vô tình loại source Infrastructure/Backup; thu hẹp thành /Backup*/ và thêm .smartbackup/ ở mọi cấp. Đã kiểm bin/, obj/, .vs/, TestResults/, *.user và kho thử nghiệm được bỏ qua; năm file source Infrastructure/Backup có trong baseline. Không có DB/fixture thật, binary build, file khóa/token riêng được stage.

## 3. Lệnh đã chạy và kết quả THỰC TẾ

Thư mục: `C:\Users\HUYNH HAU\source\PMSaoLuDuLieu\SmartBackupMove`. SDK 10.0.401; test native chạy ngoài sandbox với quyền công cụ đã cấp, chỉ fixture có marker. Không cài SDK/package mới.

```powershell
dotnet build SmartBackupMove.sln -c Debug --no-restore
dotnet test SmartBackupMove.sln --no-restore --logger trx --results-directory docs/reports/TestResults/P8_FinalVerified
dotnet msbuild tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj -getProperty:TargetFramework,TargetPlatformIdentifier
git diff --check
```

Output cuối, P8_BUILD.log/P8_TEST.log:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)
Passed! - Failed: 0, Passed: 103, Skipped: 0, Total: 103 - Core.Tests
Passed! - Failed: 0, Passed: 296, Skipped: 0, Total: 296 - IntegrationTests
Tổng: 399 passed, 0 failed, 0 skipped.
TargetFramework: net10.0-windows
TargetPlatformIdentifier: Windows
```

Hai TRX cuối tại `docs/reports/TestResults/P8_FinalVerified/`. Console runner ghi `(net10.0)` nhưng DLL nằm dưới net10.0-windows và `TestAssembly.IntegrationAssembly_TargetsNet10Windows` kiểm cả framework/platform attribute đã đạt. Có thêm **33 ca Integration** so với P7; Core vẫn 103. Test backup 1 GiB cũ cũng chạy và đạt trong toàn suite; không coi đó là benchmark restore 1 GiB.

TDD: các lệnh `dotnet test tests/SmartBackupMove.IntegrationTests --no-restore --filter ...` được chạy theo nhóm trước/sau triển khai; chỉ lỗi hành vi được tính RED:

| Log / nhóm | Kết quả thực tế khi chạy | Ý nghĩa |
|---|---|---|
| P8_RED_RESTORE / RestoreTests | 9 fail, 6 pass | Restore còn stub; vòng full/partial/WAL và đọc nội dung chưa có. Các ca âm đã chặn. |
| P8_GREEN_RESTORE / RestoreTests, ManifestStoreTests, PartialManifestTests | 87 pass, 0 fail | Service đầu và reader manifest dùng chung đạt. |
| P8_RED_RESTORE_SAFETY / RestoreSafetyTests | 1 fail, 6 pass | Chưa cảnh báo catalog mất; native junction/race tên/hủy đã an toàn. |
| P8_RED_PREVIEW / PreviewOccupiedRoot, MissingCatalogAndOriginalSource | 2 fail | Preview chưa liệt kê file xung đột; catalog mất chưa báo đối soát. |
| P8_GREEN_SAFETY | 23 pass, 0 fail | Sửa hai yêu cầu preview/cảnh báo. |
| P8_RED_ROOT_RACE / NewRootReplacedBeforeLease | 2 fail | Root mới bị thay có thể ghi vào nguồn hoặc nhận root không trống. |
| P8_GREEN_ROOT_RACE | 29 pass, 0 fail | Root guard sửa; có cả hồi quy partial. |
| P8_RED_FILTER / ForwardSlashManifestPaths | 1 fail | Filter chưa normalize slash trong mapping. |
| P8_GREEN_FINAL_RESTORE | 27 pass, 0 fail | Slash và partial legacy có WAL đạt. |
| P8_RED_PARENT_RACE / SourceRenamedIntoRestoreSubdirectory | 1 fail | Parent nhận có thể chính là nguồn đã đổi tên. |
| P8_GREEN_RESTORE_COMPLETE | 31 pass, 0 fail | Sửa parent identity và thêm hồi quy omitted input/unknown legacy. |
| P8_RED_SPACE / InsufficientRestoreSpace | 1 fail | Chưa kiểm dung lượng trước staging. |
| P8_RED_PENDING_CATALOG / PendingJobWithoutWal | 1 fail | Có job pending nhưng WAL rỗng chưa được cảnh báo. |
| P8_GREEN_PENDING_CATALOG | 33 pass, 0 fail | Mọi ca restore, space và advisory pending đạt. |
| P8_TEST / toàn solution cuối | 399 pass, 0 fail, 0 skip | Bao gồm mọi sửa và hồi quy P1–P7. |

Một lỗi fixture chụp writer.lock khi đang bị khóa đã được sửa trước chốt RED; không tính lỗi fixture đó là bằng chứng service. Trước ca pending-catalog cuối có một lượt toàn suite 398 pass; kết quả chính thức ở trên là lượt 399 sau sửa cuối.

**Phương pháp kiểm thử:** Vòng full làm backup thật, tạo RestoreService mới rồi so mọi đường file tương đối + SHA-256/bytes fixture, đủ ba tên dùng chung nội dung, Unicode và file rỗng; kiểm LastWriteUtc/Hidden. Vòng partial dùng CrashHost tiến trình riêng tự Kill thật sau MappingCommitted, RecoveryService đối soát/orphan phần chưa commit và công bố partial, rồi service mới restore đúng file.txt và báo thiếu second.txt. Có biến thể catalog bị bỏ khỏi kho và legacy partial còn WAL thật. Cả hai vòng so cây kho trước/sau restore, không thay đổi cấu trúc/bytes. Junction và Directory.Move tranh chấp là thao tác Windows thật trong fixture; không giả lập native handle bằng mock.

Fault injection riêng: StopIO gây CancellationToken hoặc ObjectDisposedException giữa copy; OccupiedIO tạo file cạnh tranh trước rename; NoSpaceIO báo dung lượng 0 (không lấp đầy ổ thật); FailIntentIO tạo job pending đã đóng catalog sạch/WAL trống. Các ca này vẫn copy/read/hash file và SQLite thật trong fixture, nhưng nguyên nhân lỗi được chèn có chủ đích.

**Git theo ngoại lệ người dùng:**

```text
Remote: https://github.com/i-am-vietnam/PMSaoLuuDuLieu.git
Nhánh: main
Baseline P1–P7: 8287952313d2805e4286c1a1b7cce45158d16828
Message: P1-P7: da review dat
Push baseline: THÀNH CÔNG, main -> main, tracking origin/main.
P8 commit: 0620f4aae16531714be0191a4e0bc984dff10893
Message: P8: khoi phuc
Push P8: THÀNH CÔNG, 8287952..0620f4a main -> main.
```

Remote ban đầu không có refs/commit. Đã chạy ls-remote, git init -b main, kiểm ignore/staged 146 file, scan các mẫu private key/token phổ biến (không thấy), git add -A, commit baseline và push -u origin main **trước sửa code P8**. Repo do tài khoản sandbox tạo khác owner Windows: git add ban đầu dừng vì dubious ownership; dùng `-c safe.directory=<đúng absolute repo>` trên từng lệnh, không đổi config global. Git diff --check baseline có whitespace Markdown/code cũ; giữ nguyên mốc đã review, không làm format lại. Diff P8 không có lỗi whitespace; cảnh báo LF→CRLF không phải build warning.

Hash/kết quả P8 ở trên được cập nhật sau khi commit/push thực tế. Bản cập nhật báo cáo được lưu bằng commit tài liệu riêng `docs: ghi hash va ket qua push P8`, giữ nguyên hai commit chức năng, không amend/force/rewrite. Không stage log/TRX, bin/obj, kho thử nghiệm, bí mật hoặc dữ liệu người dùng.

## 4. Bảng các ca kiểm thử SPEC §16 liên quan

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T01/T20 | RestoreTests.FullRoundTrip_RecreatesEveryPathAndBytesIncludingSharedUnicodeAndEmptyFiles | Đạt — ba tên nguồn dùng chung đúng một nội dung đích vẫn tạo đủ ba file, cùng cây file/bytes nguồn. |
| T10 | Các kiểm root/volume trong service; hồi quy RecoveryActionTests.WrongVolume_InspectionAndReconciliationDoNotWrite | Đạt hồi quy P7; chưa chạy volume mismatch riêng restore hoặc rút ổ vật lý. |
| T11/T20 | RestoreTests.CrashPartialRoundTrip_RestoresOnlyCommittedAndListsMissingPaths (3 biến thể) | Đạt — kill AfterMapping thật → recovery partial → restore đúng phần commit; danh sách thiếu đúng khi mất catalog hoặc legacy có WAL. |
| T11 | RestoreTests.CrashWal_RestoreDoesNotCheckpointOrChangeStore; RestoreSafetyTests.PendingJobWithoutWal_WarnsButRestoresOlderFullManifestReadOnly | Đạt — WAL/job pending chỉ cảnh báo, không chặn manifest hợp lệ và không ghi kho. |
| T12 | RestoreSafetyTests.CancelOrUnexpectedFault_NeverReportsSuccessOrChangesStore | Đạt — hủy/exception giữa copy không commit thành công, giữ kho và báo từng file. |
| T12 | Đóng form thật khi restore đang chạy | Chưa chạy — P0 cấm agent tự mở UI; code FormClosing cancel và đóng sau task, không Wait/Result. |
| T14 | RestoreSafetyTests.JunctionRestoreRoot_IsRejectedWithoutWritingTarget; JunctionInsertedDuringCopy_NeverWritesOutsideRestoreRoot | Đạt — junction thật và giữ target ngoài root không đổi. |
| T14 | RestoreSafetyTests.NewRootReplacedBeforeLease_IsRecheckedBeforeAnyFileWrite; SourceRenamedIntoRestoreSubdirectory_IsNotUsedAsOutputParent | Đạt — rename root nguồn vào leaf/parent trước ghi, source tree không đổi. |
| T15 | RestoreTests.FullRoundTrip_RecreatesEveryPathAndBytesIncludingSharedUnicodeAndEmptyFiles; Filter_RestoresOnlyChosenFileOrSubtree; RestoreSafetyTests.ForwardSlashManifestPaths_AreFilteredWithWindowsPathSemantics | Đạt — Unicode, file rỗng, timestamp/Hidden, bộ lọc file/cây con/slash. Restore đường rất dài riêng chưa benchmark; backup long-path hồi quy cũ vẫn chạy. |
| T18 | Metadata best effort và no-reparse/regular reader; hồi quy CloudPlaceholderTests/ManifestStoreTests | Đạt phần reader/giới hạn; không tuyên bố restore ACL/ADS/EFS/cloud thật. |
| T19 | RestoreTests.HostileManifest_IsRejectedBeforeCreatingRestoreRoot; RestoreSafetyTests.PartialOmittedPaths_AreValidatedAsUntrustedInput; WrongRequestedJob_IsRejectedBeforeRestoreDirectoryCreation | Đạt — traversal/rooted, đường thiếu giao mapping/traversal, JobId sai đều từ chối trước tạo output. Reader P4 regression cùng chạy. |
| T20 | RestoreTests.MissingOrCorruptMappedContent_FailsAndNeverSubstitutesSameNamedFile | Đạt — thiếu/khác hash không dùng file cùng tên thay thế. |
| T20 | RestoreSafetyTests.FinalNameOccupiedDuringCommit_DoesNotOverwriteAndKeepsStaging; PreviewOccupiedRoot_ListsConflictingPathsAndBlocksExecution | Đạt — không overwrite cả khi file xuất hiện sau preview. |
| T20 | RestoreSafetyTests.MissingCatalogAndOriginalSource_StillRestoresAndWarnsAboutReconciliation; LegacyPartialWithoutCatalog_ReportsUnknownOmissionsAndNeverClaimsFullRestore | Đạt — độc lập catalog/nguồn cũ; partial không biến thành full. |
| T24 | RestoreTests.ReadOnlyStore_WithWriterLockAndNoCatalogAccess_StillRestoresFromManifest | Đạt — writer.lock đang được giữ độc quyền không là điều kiện để restore manifest. |
| T25 | Các test full/partial/WAL/writer-lock so Capture kho trước/sau; preview không tạo output | Đạt — nguồn/kho không thay đổi cấu trúc/bytes do restore/preview. |

T21/T22 quarantine/undo thuộc P9, chưa chạy phần native hai volume. Không tính các phần chưa chạy là pass của P8.

## 5. Những điểm lệch so với SPEC và lý do

- Thêm field tùy chọn OmittedSourceRelativePaths vào schema2 thay vì đòi catalog luôn có: cần liệt kê đường thiếu khi restore partial độc lập kho trạng thái. Không thay schemaDB/owner, không sửa file manifest đã công bố. P8 đọc ngược schema2 cũ; binary P7 dùng UnmappedMemberHandling.Disallow có thể từ chối field mới, cần dùng bản P8 để đọc publication mới.
- Với legacy partial mất cả danh sách lẫn catalog, không có bằng chứng để biết tên nào chưa sao lưu. Service vẫn phục hồi bytes có mapping, nhưng báo unknown/incomplete rõ thay vì đoán hoặc tuyên bố phục hồi toàn bộ. Đây là giới hạn dữ liệu của manifest P7 cũ.
- Source cũ không cần tồn tại. Root mới cần parent tồn tại để lấy lease trước CreateNew; không tự tạo nhiều cấp ancestor chưa biết. Folder dialog có thể chọn/tạo leaf, hoặc người dùng nhập leaf mới dưới parent đã có.
- Metadata theo khả năng hỗ trợ như SPEC: giữ bytes, LastWriteUtc và thuộc tính đã liệt kê; ACL/ADS/EFS/hardlink topology/thư mục rỗng không có mapping chưa bảo toàn. Cảnh báo metadata không làm bytes đã xác minh bị trình bày là mất.
- Báo cáo chứa hash/push thực tế được cập nhật bằng commit tài liệu sau commit chức năng P8, vì file không thể chứa hash chính commit bao gồm nó. Không amend/rewrite hai commit được yêu cầu.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau

- Chưa mở/test tương tác UI, đóng cửa sổ thật, mất điện phần cứng, rút ổ, network share hoặc cloud/EFS thật. Backend cancellation/race/native junction đã kiểm theo bảng. Flush/rename không là bảo đảm sống sót mọi lỗi thiết bị.
- Legacy partial không catalog có thể chỉ biết mappings phục hồi được, không biết đầy đủ tên thiếu; UI/result báo unknown và job chưa đầy đủ. Không dùng partial/restore-success như bằng chứng baseline hoặc quyền cleanup; chính sách P6/P7 giữ nguyên.
- File staging/final dở được giữ; root sau lỗi không còn trống, lần chạy tiếp cần root trống khác. Chưa có resume/garbage collection cho restore. Không tự xóa hoặc ghi đè để thử lại.
- Các check dung lượng có thể mất hiệu lực do tiến trình khác dùng ổ sau kiểm; lỗi I/O vẫn giữ dữ liệu và báo thất bại. Chưa benchmark restore file 1 GiB/kho rất lớn; buffer streaming không thay cho đo hiệu năng riêng.
- Advisory catalog không bắt buộc và không ghi kho. Với legacy cần WAL, snapshot scratch P7 có thể bị từ chối nếu WAL hỏng/tail không được xác nhận đầy đủ; bytes restore vẫn dựa manifest/hash, danh sách thiếu chuyển unknown. Không sửa/cắt/xóa WAL/SHM gốc.
- Reviewer độc lập chỉ đọc phát hiện hai Important về identity root/parent bị đổi tên. Đã có RED thực, sửa và reviewer xác nhận đóng cả hai, không còn Critical/Important trong phạm vi rà lại. Lượt test toàn solution cuối xác minh các sửa cùng advisory catalog mới. P8 vẫn cần review mốc của dự án trước P9.
- P9 chỉ được triển khai sau P8 review đạt và phải có test NTFS hai volume/handle quarantine/undo; các nút Move/dọn nguồn vẫn khóa.
