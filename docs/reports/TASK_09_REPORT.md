# TASK 09 — Move vào quarantine và hoàn tác

## 1. Tóm tắt đã làm

Ngày 14/12/2026. Đã đọc P0/P9, SPEC §9.1–9.4, §5.3, §11.4, AGENTS và SAFETY_RULES. Git bắt đầu sạch trên main, HEAD c4b58a03da6047e5c104c933ec060c3af513e925. Quyền commit/push áp dụng theo ngoại lệ P9 của người dùng.

Đã triển khai policy với từng lý do khóa riêng, phiên giữ handle nguồn DELETE|GENERIC_READ/share READ và đích read/share READ, root/parent leases, native identity/final path, hash toàn file và đối chiếu bytes trên chính handle. Token nội bộ một lần, không serialize, hết hiệu lực khi phiên đóng. Policy không tự cấp quyền Move.

Cleanup dùng catalog/journal/ManifestStore hiện có: job full BackupVerified, ManifestDurable=1, manifest schema1 đầy đủ, mapping mới nhất theo root/path, không recovery chờ, digest và xác nhận Move/danh sách còn hạn. Ghi CleanupIntent bền vững trước rename qua handle, ReplaceIfExists=false; sau đó ghi SourceQuarantined. Exception/hủy không báo thành công; lỗi sau intent được lưu rõ để đối soát. Không có xóa nguồn/quarantine hoặc xóa thư mục nguồn rỗng.

Recovery chỉ kiểm tra khi mở; người dùng chọn hoàn tác về nguồn hoặc đường tương đối khác, không ghi đè. UndoIntent lưu đích trước rename; lỗi ngay sau rename được nhận diện và người dùng xác minh/ghi nhận lại. CleanupIntent chưa rename có lựa chọn xác minh và ghi nhận nguồn chưa bị dọn; target quarantine bị file khác chiếm được giữ nguyên. Journal P7 chưa có marker chỉ quan sát, không được cấp thao tác đổi tên.

**MoveFeatureVerified=false ở cả UI và API sản phẩm.** Hai root C:\SBM_Test_Src và D:\SBM_Test_Dst đều không tồn tại, xác nhận cả ngoài sandbox. Không tạo root, mount, format hoặc sử dụng dữ liệu thật. Native hai volume chưa được chứng minh; các test khác không thay bằng chứng này. UI có danh sách xác nhận root/volume/file/byte/quarantine và câu “Dung lượng ổ nguồn CHƯA được giải phóng”; không tự mở UI.

## 2. Danh sách file tạo mới / sửa

Tạo mới:

- docs/P9_PLAN_VI.md; docs/reports/TASK_09_REPORT.md.
- src/SmartBackupMove.Core/Models/MoveModels.cs.
- src/SmartBackupMove.Infrastructure/Cleanup/QuarantineLease.cs.
- src/SmartBackupMove.Infrastructure/Cleanup/SourceQuarantineService.cs.
- src/SmartBackupMove.Infrastructure/Cleanup/SourceQuarantineService.Move.cs.
- src/SmartBackupMove.Infrastructure/Persistence/CleanupJournal.cs.
- src/SmartBackupMove.Infrastructure/Windows/NativeRename.cs.
- src/SmartBackupMove.Infrastructure/Windows/StableFileSession.cs.
- src/SmartBackupMove.Infrastructure/Windows/VerificationToken.cs.
- src/SmartBackupMove.WinForms/CleanupForm.cs.
- tests/SmartBackupMove.IntegrationTests/CleanupMigrationTests.cs.
- tests/SmartBackupMove.IntegrationTests/MoveGateTests.cs.
- tests/SmartBackupMove.IntegrationTests/MovePreflightTests.cs.
- tests/SmartBackupMove.IntegrationTests/MoveTwoVolumeTests.cs.
- tests/SmartBackupMove.IntegrationTests/NativeRenameTests.cs.
- tests/SmartBackupMove.IntegrationTests/QuarantineUndoTests.cs.
- tests/SmartBackupMove.IntegrationTests/VerificationTokenTests.cs.

Sửa:

- README.md; docs/DECISIONS.md.
- src/SmartBackupMove.Core/Models/CatalogRecords.cs, CleanupContext.cs, OperationState.cs, RecoveryModels.cs.
- src/SmartBackupMove.Core/Planning/CleanupPolicy.cs.
- src/SmartBackupMove.Infrastructure/Backup/BackupExecutor.cs.
- src/SmartBackupMove.Infrastructure/Persistence/CatalogSchema.cs, SqliteBackupCatalog.cs, SqliteDatabase.cs, SqliteOperationJournal.cs.
- src/SmartBackupMove.Infrastructure/Planning/PlanningService.cs.
- src/SmartBackupMove.Infrastructure/Recovery/RecoveryService.cs, RecoveryService.Actions.cs.
- src/SmartBackupMove.Infrastructure/Windows/NativeMethods.cs.
- src/SmartBackupMove.WinForms/MainForm.cs, MainForm.Designer.cs, RecoveryForm.cs.
- tests/SmartBackupMove.Core.Tests/CleanupPolicyTests.cs.
- tests/SmartBackupMove.IntegrationTests/CatalogRecoveryTests.cs, RecoveryMigrationTests.cs, CleanupInspectionTests.cs.

Các log .log là chứng cứ cục bộ, được .gitignore loại khỏi Git. Không thêm dependency/đổi owner.json.

## 3. Lệnh đã chạy và kết quả THỰC TẾ

TDD có RED hành vi rồi GREEN: policy (6 fail → 32 pass nhóm policy), primitive/migration (4 fail → 4 pass), token/undo (6 fail/2 pass → 8 pass nhóm đầu), khóa API (1 fail → 1 pass), acknowledge intent trước rename (1 fail → pass), lưu ErrorCode sau undo rename (1 fail → pass), quarantine target bị chiếm (1 fail → pass). Nhóm undo cuối có 7 pass. Preflight âm có 9 pass; đã sửa assertion dùng đúng InvalidDataException của reader cho manifest phần. Bộ native hai volume được viết nhưng không thể chạy RED/GREEN thật vì thiếu roots, không tính là đạt TDD native.

Lệnh cuối trong SmartBackupMove:

```powershell
dotnet build SmartBackupMove.sln --no-restore --verbosity quiet
$env:SBM_TEST_SRC_ROOT='C:\SBM_Test_Src'
$env:SBM_TEST_DST_ROOT='D:\SBM_Test_Dst'
dotnet test SmartBackupMove.sln --no-build --no-restore --verbosity normal
```

Output tóm tắt THỰC TẾ (P9_FINAL_BUILD.log, P9_FINAL_TESTS.log):

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)

Core.Tests:        Total tests: 109; Passed: 109; Failed: 0; Skipped: 0
IntegrationTests: Total tests: 326; Passed: 320; Failed: 0; Skipped: 6
Tổng:             Total tests: 435; Passed: 429; Failed: 0; Skipped: 6
Test Run Successful. Exit code 0.
```

IntegrationTests chạy assembly bin/Debug/net10.0-windows/SmartBackupMove.IntegrationTests.dll. TestAssembly.IntegrationAssembly_TargetsNet10Windows đạt, kiểm tra cả TargetFrameworkAttribute .NETCoreApp v10.0 và TargetPlatformAttribute Windows. Dòng host báo net10.0 không thay TargetFramework net10.0-windows của project.

Skip thực tế: “Thư mục hai volume không tồn tại: C:\SBM_Test_Src; D:\SBM_Test_Dst. Không tạo root; MoveFeatureVerified=false.” Sáu mục discovery gồm bốn Fact và hai Theory (tổng 14 kịch bản nếu có môi trường; Theory bị Skip trước khi mở rộng InlineData).

Phân biệt chứng cứ: NativeRenameTests (3 ca), QuarantineUndoTests (7 ca), migration và preflight dùng I/O thật trên fixture tự tạo có marker cục bộ. FaultAfterUndoRename ném IOException tại checkpoint ngay sau rename native thật; không phải kill process. Các test kill CrashHost/WAL và round-trip P8 vẫn đạt trong suite hồi quy; không thay chứng cứ crash Move hai volume. Bộ MoveTwoVolumeTests chưa chạy I/O vì Skip.

Đối chiếu API native theo tài liệu Microsoft: [FILE_RENAME_INFO](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_rename_info) và [SetFileInformationByHandle](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-setfileinformationbyhandle). ReplaceIfExists=false, RootDirectory=NULL và đích full path; các test primitive thật xác minh rename/không replace trên Windows của máy này.

Rà mã bằng rg `File\.Delete|Directory\.Delete|File\.Move|\.Wait\(|\.Result\b` trong src: không có File.Delete/Directory.Delete hay File.Move trên nguồn. File.Move còn lại là commit staging/final đích và manifest no-replace; File.Delete/Directory.Delete thuộc InspectionCatalogCopy dọn scratch riêng có marker. Wait đồng bộ chỉ trong gate nội bộ BackupStoreSession; UI/cleanup dùng DisposeAsync, không Wait/Result task trên UI. Các test dọn đúng fixture marker + biên đường dẫn, không dọn root người dùng cấp.

Git: kiểm tra .gitignore vẫn loại bin/obj/.vs/TestResults/*.user, .smartbackup mọi cấp và logs; không đưa bí mật/dữ liệu thật vào commit. `git ls-remote origin refs/heads/main` trước commit trả c4b58a03da6047e5c104c933ec060c3af513e925, trùng baseline; không force/rewrite.

Git chức năng P9: fde104336fb92206a2bc6f45b8649582c8e29b5c — `P9: move vao quarantine` (41 file, 1193 insertions, 45 deletions).
Push chức năng P9: `git push origin main` thành công, exit 0; output `c4b58a0..fde1043 main -> main`, remote https://github.com/i-am-vietnam/PMSaoLuuDuLieu.git.
Báo cáo được cập nhật hash/kết quả push thực tế bằng commit tài liệu tiếp sau commit chức năng, rồi push origin main theo yêu cầu. Hash commit tài liệu sau cùng được trả ở câu trả lời, không tự chứa hash của chính nó. Không force/amend/rewrite history.

## 4. Bảng các ca kiểm thử SPEC §16 liên quan

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T06 | MoveTwoVolumeTests.ChangedEvidence_NeverQuarantinesSource: swapped-source | Chưa chạy: Skip thiếu roots hai volume. Không suy ra đạt từ policy. |
| T07 | ChangedEvidence_NeverQuarantinesSource: stale-index, missing-destination, edited-destination | Chưa chạy: Skip hai volume. Các hồi quy backup P5/P6 vẫn đạt. |
| T12 | CancellationBeforeRename_KeepsSourceAndConsumesToken; InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource: cancel | Chưa chạy: Skip hai volume. |
| T14 | LiveSession_RejectsCompetingWriterAndParentRenameOrJunctionReplacement | Chưa chạy: Skip hai volume. Kiểm rename cha là tiền đề chặn thay junction; chưa tạo junction trong Move thật. |
| T14 | NativeRenameTests.MoveHandle_BlocksWriterDeleteAndParentReplacement | Đạt: native cục bộ chặn writer/delete/rename cha; không tính bằng chứng hai volume. |
| T17/T18 | CleanupPolicyTests thiếu từng điều kiện distinct identity/volume/single link/ADS/EFS/cloud/reparse; mặc định/Backup/scan/manifest/xác nhận | Đạt: 32 ca policy; boolean không cấp quyền thực thi. Không chạy EFS/cloud provider thật cho Move. |
| T17 | MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation: same-volume | Đạt I/O cục bộ: giữ nguồn, không tạo quarantine. |
| T21 | FaultAfterRenameBeforeJournal_RecoveryOffersExplicitUndoWithoutOverwrite | Chưa chạy: Skip hai volume; checkpoint crash là exception mô phỏng, không kill Move. |
| T21 | QuarantineUndoTests.ExplicitUndo_RestoresOwnedBytesAndRecordsHistory (CleanupIntent/SourceQuarantined); FaultAfterUndoRename_IsObservedAndExplicitlyAcknowledgedOnRestart | Đạt: marker/journal/file thật, Inspect không ghi, undo native, lỗi sau rename có ErrorCode và được ghi nhận theo lựa chọn. |
| T21 | IntentBeforeRename_SourceKept_CanBeExplicitlyResolvedAfterFreshProof; IntentBeforeRename_OccupiedQuarantineTarget_PreservesWinnerAndResolvesOnlyKeptSource | Đạt: giải quyết intent chưa dọn, không đổi/xóa file winner quarantine. |
| T22 | QuarantineUndoTests.UndoOccupiedOriginal_RefusesOverwriteAndAllowsExplicitAlternative; NativeRenameTests.HandleRename_OccupiedTargetDoesNotReplace | Đạt I/O native cục bộ: giữ file winner và khôi phục đến tên khác. |
| T22 | InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource: occupied | Chưa chạy: Skip hai volume. |
| T19/T25 | QuarantineUndoTests.InvalidMarker_RefusesWithoutTouchingSourceOrQuarantine; CleanupInspectionTests | Đạt: marker sai/legacy chỉ quan sát, không nhận quyền từ tên thư mục. |
| T24/T25 | MoveGateTests.UnverifiedProductGate_RejectsBeforeOpeningOrCreatingAnything; MovePreflightTests (9 ca) | Đạt: public gate khóa trước I/O; Backup/xác nhận/digest/job/manifest phần/recovery/same-volume giữ nguồn. |
| T25 | VerificationTokenTests; CleanupMigrationTests.Version3To4_PreservesCleanupHistoryAndAddsNullableUndoProof; migrations v1/v2 hồi quy | Đạt: token không public/serialize/reuse/sau hết phiên; DB4 giữ history và proof cũ. |
| T01/T11/T20 | Bộ round-trip/CrashHost/manifest partial P8 trong toàn solution | Đạt hồi quy, không dùng để mở gate Move. |
| T21/T22 | NativeMoveAndUndo_PreservesIdentityAndBothCopies | Chưa chạy: Skip hai volume. |

## 5. Những điểm lệch so với SPEC và lý do

- Chưa có chứng cứ native hai volume; thực hiện đúng ngoại lệ Skip và giữ khóa, không tuyên bố Move sẵn sàng sử dụng. Không tự tạo hai root thiếu. Native TDD thực tế còn mở, dù test body đã có và compile.
- Quarantine chỉ hỗ trợ ngoài cả hai cây nguồn/đích, parent tồn tại. SPEC cho phép nằm trong nguồn khi scanner hiểu marker; MVP chọn phạm vi chặt hơn để không bỏ qua dữ liệu nguồn bằng tên thư mục. Marker mới riêng quarantine gắn StoreId/root identities; owner.json giữ nguyên hợp đồng P2.
- Job/manifest Backup lịch sử không đổi Mode. CleanupRequest chọn Move sau backup theo §5.3; chỉ dịch vụ có token/handle mới được cấp CleanupEligible. Không sửa manifest đã công bố để giả lập job Move. Xác nhận phải dùng digest job, danh sách cụ thể, UTC trong 15 phút và được kiểm lại trước rename.
- Schema catalog tăng 3→4 bằng migration transaction, thêm ba cột undo/error trên CleanupOperations, không tạo kho trạng thái song song. Reader cũ không hiểu DB4; dùng binary P9 trở lên. Các test v1/v2 được cập nhật kỳ vọng version4 và insert cột tường minh; test bảo toàn dữ liệu cũ vẫn đạt.
- Đường hoàn tác khác giới hạn bên trong root nguồn, không vào .smartbackup. File khác chiếm tên không bị sửa; thất bại giữ journal/file để người dùng đối soát. Không có garbage collection cho quarantine hoặc thư mục operation trống.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau

- Chưa chạy thật Move hai volume, nguồn đổi ở thời điểm race, junction thay cha trong Move, hủy sau intent trong Move, crash Move/undo hai volume. Gate bắt buộc giữ false đến khi đủ môi trường, chạy toàn bộ ca native và được review. Native primitive cục bộ và boolean policy không đủ để mở gate.
- Chưa mở UI theo P0; layout/đóng cửa sổ thật cần người dùng kiểm. Backend dùng worker/async/cancellation, DisposeAsync; không tuyên bố đã kiểm UI trực quan. Không mở dữ liệu thật, không mount/format/rút ổ, không thử mất điện phần cứng/EFS/cloud provider thật.
- Quarantine giữ dung lượng trên nguồn. Không cam kết dữ liệu đích không hỏng/sửa về sau; “đã xác minh” chỉ nói về phiên bytes ổn định hiện tại (§9.4). Restore/kiểm tra định kỳ và thiết bị độc lập vẫn cần thiết.
- Rà độc lập chỉ đọc theo skill requesting-code-review phát hiện Important intent trước rename không có đường giải quyết. Đã viết RED, sửa và bổ sung ca winner quarantine; reviewer rà lại xác nhận không còn Critical/Important trong delta đã xét. Review tĩnh không thay native tests đang Skip.
- Trước lượt cuối từng chạy nhầm build test khi testhost suite trước còn giữ DLL, có retry copy warning; đã chờ kết thúc, chạy tuần tự lượt build/test cuối đạt 0 warning/error. Không có test đang chạy khi commit.
- Không làm P10 (benchmark/đóng gói/tính năng xóa vĩnh viễn). Báo cáo này không tự công nhận mốc native Move đã đạt.
