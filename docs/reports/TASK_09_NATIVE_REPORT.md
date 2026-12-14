# TASK 09 NATIVE — Kiểm chứng thật trên hai volume
**Kết quả hiện tại sau review: đã sửa lỗi chuyển trạng thái; native 14/14 đạt, toàn solution 447/447 đạt, 0 fail/skip; MoveFeatureVerified=true. Xem mục “Sửa sau review” ở cuối. Sáu mục đầu giữ lại kết quả lần kiểm chứng trước sửa làm lịch sử, không phải trạng thái hiện tại.**

## 1. Tóm tắt đã làm

Ngày 14/12/2026. Đã đọc PROMPTS_CODEX_THEO_GIAI_DOAN.md P0, AGENTS.md, SAFETY_RULES và bộ test P9 hiện có. Đây chỉ là kiểm chứng native, không thêm tính năng hoặc sửa logic an toàn. Git bắt đầu sạch (git status --porcelain=v1 không có output), HEAD 365d73438dbc40cb0b09a904d6df5a49ed4fee80.

Điều kiện môi trường đạt trước khi chạy:

| Thư mục | Tồn tại | Filesystem | Volume GUID |
|---|---|---|---|
| C:\SBM_Test_Src | Có, Directory, không reparse | NTFS | 79390f44-c0b3-4ecc-8072-6eb254d000a3 |
| D:\SBM_Test_Dst | Có, Directory, không reparse | NTFS | 1b35c27a-7ba7-45d9-a077-19bcef301103 |

Hai GUID khác nhau. Không tạo root, mount hoặc format ổ. Biến môi trường chỉ đặt trong tiến trình chạy test. Bộ MoveTwoVolumeTests đã chạy thật 14/14 kịch bản (không còn 6 mục discovery Skip như phiên trước), kết quả 10 đạt / 4 thất bại / 0 skip.

**Không đủ điều kiện mở Move. MoveFeatures.MoveFeatureVerified giữ nguyên false. Không commit/push vì có test fail.** Không sửa mã nguồn, không sửa test để đổi kết quả. Không mở UI hoặc đụng dữ liệu thật.

## 2. Danh sách file tạo mới / sửa

- Tạo mới: docs/reports/TASK_09_NATIVE_REPORT.md (báo cáo này, để chưa commit theo yêu cầu khi test fail).
- Log cục bộ được Git ignore: docs/reports/P9_NATIVE_VERIFY.log, P9_NATIVE_SOLUTION.log, P9_NATIVE_BUILD.log.
- TRX cục bộ được Git ignore: TestResults/P9Native/P9_NATIVE_VERIFY.trx; TestResults/P9NativeSolution/P9_NATIVE_SOLUTION.trx.
- Không sửa bất kỳ file code/test/config/owner.json nào. Không đổi cờ MoveFeatures.MoveFeatureVerified.

## 3. Lệnh đã chạy và kết quả THỰC TẾ

Kiểm tra chỉ đọc trước test: git status --porcelain=v1; Get-Item -LiteralPath C:\SBM_Test_Src,D:\SBM_Test_Dst; Get-Volume -DriveLetter C,D. Kết quả Git sạch và hai volume NTFS khác nhau như bảng trên. Hai thư mục không có entry trước chạy.

Chạy trong SmartBackupMove:

```powershell
$env:SBM_TEST_SRC_ROOT='C:\SBM_Test_Src'
$env:SBM_TEST_DST_ROOT='D:\SBM_Test_Dst'
$nativeFilter='FullyQualifiedName~MoveTwoVolumeTests|FullyQualifiedName~NativeRenameTests|FullyQualifiedName~QuarantineUndoTests|FullyQualifiedName~VerificationTokenTests|FullyQualifiedName~MovePreflightTests|FullyQualifiedName~MoveGateTests|FullyQualifiedName~CleanupMigrationTests|FullyQualifiedName~CleanupInspectionTests'
dotnet test tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj --no-restore --filter $nativeFilter --logger 'trx;LogFileName=P9_NATIVE_VERIFY.trx' --results-directory TestResults/P9Native --verbosity normal
dotnet test SmartBackupMove.sln --no-restore --logger 'trx;LogFileName=P9_NATIVE_SOLUTION.trx' --results-directory TestResults/P9NativeSolution --verbosity normal
dotnet build SmartBackupMove.sln --no-restore --verbosity quiet
```

Output tóm tắt thực tế:

```text
Nhóm native và liên quan: Total 41; Passed 37; Failed 4; Skipped 0. Exit 1.
Riêng MoveTwoVolumeTests: Total 14; Passed 10; Failed 4; Skipped 0.
Nhóm liên quan còn lại:   Total 27; Passed 27; Failed 0; Skipped 0.

Toàn solution:
Core.Tests:        Total 109; Passed 109; Failed 0; Skipped 0.
IntegrationTests: Total 334; Passed 330; Failed 4; Skipped 0.
Tổng:             Total 443; Passed 439; Failed 4; Skipped 0. Exit 1.
Test Run Failed.

Build riêng sau đó:
Build succeeded.
    0 Warning(s)
    0 Error(s)
Exit 0.
```

IntegrationTests vẫn là net10.0-windows; TestAssembly.IntegrationAssembly_TargetsNet10Windows đạt trong toàn suite. Không lấy thông báo build thành công để phủ nhận test thất bại. Test runner của lệnh solution ghi đè TRX cùng tên sau Core; file TRX cuối chứa IntegrationTests, còn toàn bộ kết quả Core 109 pass vẫn có trong P9_NATIVE_SOLUTION.log. Counters TRX native: executed=41, failed=4, notExecuted=0; TRX Integration solution: executed=334, failed=4, notExecuted=0.

Bốn lỗi tái hiện ở cả lượt lọc và toàn solution:

1. MoveTwoVolumeTests.NativeMoveAndUndo_PreservesIdentityAndBothCopies, dòng 22: Assert.True thất bại; result.Error = `Move chưa hoàn tất; giữ/đối soát nguồn: IOException: Mapping operation đã đổi trạng thái.` Không chứng minh được vòng Move/undo thành công.
2. MoveTwoVolumeTests.FaultAfterRenameBeforeJournal_RecoveryOffersExplicitUndoWithoutOverwrite, dòng 102: Assert.False(File.Exists(f.File)) thất bại, Actual=True. Nguồn vẫn còn; test chưa đến checkpoint lỗi sau rename. Không coi đây là chứng cứ crash sau rename đã đạt.
3. MoveTwoVolumeTests.InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource(scenario: "cancel"), dòng 90: Assert.Contains không tìm thấy recovery item/action AcknowledgeSourceKept; Collection=[]. Chưa đến điểm intent bền vững để thử hủy tại checkpoint dự kiến.
4. Cùng test trên với scenario "occupied", dòng 90: cùng lỗi Collection=[]. Chưa đến checkpoint tạo file chiếm target sau intent.

Đối chiếu chỉ đọc chỉ ra chỗ không khớp trạng thái: src/SmartBackupMove.Infrastructure/Persistence/SqliteBackupCatalog.cs:73 chuyển Operations từ MappingCommitted sang BackupVerified khi hoàn tất manifest. src/SmartBackupMove.Infrastructure/Cleanup/SourceQuarantineService.Move.cs:100 chỉ UPDATE cấp CleanupEligible nếu state thuộc MappingCommitted/SourceRestored/CleanupEligible, thiếu BackupVerified. Với job vừa backup hoàn tất, UPDATE trả 0, ném lỗi trên trước RecordCleanupIntentAsync và trước rename. Đây là lỗi chặn sớm; không tự sửa hay nới điều kiện trong phiên kiểm chứng này.

Đã kiểm tra sau các lượt test bằng Get-ChildItem -LiteralPath trên đúng hai root: C:\SBM_Test_Src có 0 entry; D:\SBM_Test_Dst có 0 entry. Fixture tự tạo GUID child có marker, tự dọn đúng child; agent không chạy lệnh xóa thủ công. Không còn dữ liệu test dưới hai root, không thay nội dung ngoài fixture.

Git: không tạo commit, không chạy push. Không áp dụng ngoại lệ commit/push vì toàn bộ test chưa đạt; hash commit mới và kết quả push mới: không có.

## 4. Bảng các ca kiểm thử SPEC §16 liên quan

Bảng native và các nhóm liên quan dưới đây lấy trực tiếp tên/outcome từ P9_NATIVE_VERIFY.trx. “Chạy thật — hai volume” là test body đã chạy trên C:/D:; không có nghĩa tất cả checkpoint trong body đã đến được. Bốn ca fail dừng như mục 3. Các test liên quan cục bộ không được tính thay cho chứng cứ hai volume.

| Tên test | Chạy thật / Skip | Kết quả |
|---|---|---|
| CleanupInspectionTests.CleanupRestart_OnlyObservesIdentityAndNeverContinuesMove(scenario: "different", original: False, quarantined: False, message: "Dừng kiểm tra") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| CleanupInspectionTests.CleanupRestart_OnlyObservesIdentityAndNeverContinuesMove(scenario: "quarantine", original: False, quarantined: True, message: "Đã vào quarantine") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| CleanupInspectionTests.CleanupRestart_OnlyObservesIdentityAndNeverContinuesMove(scenario: "source", original: True, quarantined: False, message: "Chưa dọn") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| CleanupMigrationTests.Version3To4_PreservesCleanupHistoryAndAddsNullableUndoProof | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MoveGateTests.UnverifiedProductGate_RejectsBeforeOpeningOrCreatingAnything | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(scenario: "approval", reason: "xác nhận") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(scenario: "backup", reason: "xác nhận") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(scenario: "digest", reason: "kế hoạch") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(scenario: "list", reason: "xác nhận") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(scenario: "not-durable", reason: "đối soát") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(scenario: "old-confirmation", reason: "xác nhận") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(scenario: "partial", reason: "Manifest") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(scenario: "pending-recovery", reason: "đối soát") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MovePreflightTests.InvalidJobEvidence_IsRejectedBeforeQuarantineCreation(scenario: "same-volume", reason: "cùng volume") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| MoveTwoVolumeTests.CancellationBeforeRename_KeepsSourceAndConsumesToken | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.ChangedEvidence_NeverQuarantinesSource(scenario: "backup-mode") | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.ChangedEvidence_NeverQuarantinesSource(scenario: "edited-destination") | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.ChangedEvidence_NeverQuarantinesSource(scenario: "manifest-not-durable") | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.ChangedEvidence_NeverQuarantinesSource(scenario: "missing-destination") | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.ChangedEvidence_NeverQuarantinesSource(scenario: "pending-recovery") | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.ChangedEvidence_NeverQuarantinesSource(scenario: "stale-confirmation") | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.ChangedEvidence_NeverQuarantinesSource(scenario: "stale-index") | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.ChangedEvidence_NeverQuarantinesSource(scenario: "swapped-source") | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.FaultAfterRenameBeforeJournal_RecoveryOffersExplicitUndoWithoutOverwrite | Chạy thật — hai volume | Thất bại — xem mục 3 |
| MoveTwoVolumeTests.InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource(scenario: "cancel") | Chạy thật — hai volume | Thất bại — xem mục 3 |
| MoveTwoVolumeTests.InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource(scenario: "occupied") | Chạy thật — hai volume | Thất bại — xem mục 3 |
| MoveTwoVolumeTests.LiveSession_RejectsCompetingWriterAndParentRenameOrJunctionReplacement | Chạy thật — hai volume | Đạt |
| MoveTwoVolumeTests.NativeMoveAndUndo_PreservesIdentityAndBothCopies | Chạy thật — hai volume | Thất bại — xem mục 3 |
| NativeRenameTests.HandleRename_KeepsIdentityAndBytes_AndCanUndoWithoutReplace | Chạy thật — nhóm liên quan cục bộ | Đạt |
| NativeRenameTests.HandleRename_OccupiedTargetDoesNotReplace | Chạy thật — nhóm liên quan cục bộ | Đạt |
| NativeRenameTests.MoveHandle_BlocksWriterDeleteAndParentReplacement | Chạy thật — nhóm liên quan cục bộ | Đạt |
| QuarantineUndoTests.ExplicitUndo_RestoresOwnedBytesAndRecordsHistory(state: "CleanupIntent") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| QuarantineUndoTests.ExplicitUndo_RestoresOwnedBytesAndRecordsHistory(state: "SourceQuarantined") | Chạy thật — nhóm liên quan cục bộ | Đạt |
| QuarantineUndoTests.FaultAfterUndoRename_IsObservedAndExplicitlyAcknowledgedOnRestart | Chạy thật — nhóm liên quan cục bộ | Đạt |
| QuarantineUndoTests.IntentBeforeRename_OccupiedQuarantineTarget_PreservesWinnerAndResolvesOnlyKeptSource | Chạy thật — nhóm liên quan cục bộ | Đạt |
| QuarantineUndoTests.IntentBeforeRename_SourceKept_CanBeExplicitlyResolvedAfterFreshProof | Chạy thật — nhóm liên quan cục bộ | Đạt |
| QuarantineUndoTests.InvalidMarker_RefusesWithoutTouchingSourceOrQuarantine | Chạy thật — nhóm liên quan cục bộ | Đạt |
| QuarantineUndoTests.UndoOccupiedOriginal_RefusesOverwriteAndAllowsExplicitAlternative | Chạy thật — nhóm liên quan cục bộ | Đạt |
| VerificationTokenTests.ProductMoveGateRemainsFalseWithoutNativeTwoVolumeEvidence | Chạy thật — nhóm liên quan cục bộ | Đạt |
| VerificationTokenTests.TokenCannotBeConstructedPubliclyOrSerialized | Chạy thật — nhóm liên quan cục bộ | Đạt |
| VerificationTokenTests.TokenIsBoundToLiveOwnerAndCanOnlyBeUsedOnce | Chạy thật — nhóm liên quan cục bộ | Đạt |

Đối chiếu SPEC:

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T06 | ChangedEvidence_NeverQuarantinesSource: swapped-source | Đạt thật hai volume, giữ nguồn bị thay. |
| T07 | ChangedEvidence_NeverQuarantinesSource: stale-index/missing-destination/edited-destination | Đạt thật hai volume, không tin chỉ mục cũ hoặc bản đích sai/mất. |
| T12 | CancellationBeforeRename_KeepsSourceAndConsumesToken | Đạt thật hai volume, hủy trước rename giữ nguồn, token không tái dùng. |
| T12/T21 | InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource: cancel/occupied | Thất bại cả hai; chưa đến checkpoint sau intent, recovery rỗng. |
| T14 | LiveSession_RejectsCompetingWriterAndParentRenameOrJunctionReplacement; NativeRenameTests.MoveHandle_BlocksWriterDeleteAndParentReplacement | Đạt, writer/rename cha bị chặn. Test không tạo junction thay thế thật; chỉ thử chặn tiền đề đổi/xóa cha. |
| T17/T18 | MovePreflightTests, VerificationTokenTests và hồi quy CleanupPolicyTests/CloudPlaceholderTests trong toàn suite | Đạt nhóm hiện có; không tuyên bố EFS/cloud provider thật được thử trong Move. |
| T21 | FaultAfterRenameBeforeJournal_RecoveryOffersExplicitUndoWithoutOverwrite | Thất bại, nguồn còn, checkpoint sau rename chưa chạy. |
| T21/T22 | NativeMoveAndUndo_PreservesIdentityAndBothCopies | Thất bại ở Move do không cấp được CleanupEligible, chưa chứng minh undo hai volume. |
| T21/T22 | QuarantineUndoTests và NativeRenameTests no-replace | Đạt I/O native cục bộ; không thay hai ca forward Move đang fail. |
| T24/T25 | MoveGateTests, CleanupMigrationTests, CleanupInspectionTests, TestAssembly.IntegrationAssembly_TargetsNet10Windows | Đạt; public Move vẫn khóa, dữ liệu fixture/metadata an toàn và schema/target framework không đổi. |

## 5. Những điểm lệch so với SPEC và lý do

- Không bật Move và không commit/push theo điều kiện trực tiếp của người dùng khi có bất kỳ test fail. Không có thay đổi tính năng, patch logic an toàn hoặc nới assertion cho test qua.
- Hai volume đã có thật và toàn bộ test trước đây Skip đã chạy; kết quả chứng minh P9 hiện chưa đạt mốc native. Việc hết Skip không đủ nếu còn Fail.
- Theo yêu cầu chỉ kiểm chứng, chỉ truy vết lỗi bằng output và đọc code. Không thay trạng thái catalog, giữ lại fixture, thêm instrumentation hay sửa test để chẩn đoán sâu hơn. Fixture tự dọn sạch đúng vùng test sau khi kết thúc.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau

- Cần một phiên sửa lỗi riêng cho hợp đồng chuyển trạng thái sau manifest, giữ nguyên mọi điều kiện full manifest, token/handle, recovery, source/destination proof và journal. Sau đó chạy lại đủ native hai volume và toàn solution trước khi xét bật gate.
- Bốn ca fail hiện chưa đi qua điểm gián đoạn mong muốn; không được xem 10 ca pass còn lại, 27 ca liên quan hoặc build thành công là chứng cứ đã xử lý crash/intent/undo forward hai volume.
- Chưa thử UI, mất điện phần cứng, EFS/cloud provider thật hoặc thay junction trực tiếp trong phiên Move. Không làm thêm tính năng để che các giới hạn này.
- Báo cáo được để chưa commit theo yêu cầu. Mã nguồn và cờ Move giữ nguyên HEAD ban đầu; lần kiểm chứng tiếp theo cần xử lý báo cáo chưa commit trước bước yêu cầu Git sạch.
### Sửa sau review

**Kết luận hiện tại:** bản sửa đã qua native hai volume và toàn solution trước/sau bật cờ, tất cả 0 fail/0 skip. MoveFeatures.MoveFeatureVerified=true. Không đổi schema/owner.json, không thêm tính năng, dependency, writer bypass hay nới điều kiện manifest/token/handle/journal/no-overwrite.

**Nguyên nhân và bản sửa tối thiểu**

- Backup hoàn tất đã chuyển Operations.State sang BackupVerified. SQL cấp CleanupEligible lại nhận MappingCommitted/SourceRestored/CleanupEligible, nên cập nhật 0 dòng cho chính job đủ điều kiện.
- Đổi SQL thành BackupVerified/SourceRestored/CleanupEligible. MappingCommitted bị loại vì state machine không cho nhảy thẳng sang CleanupEligible. CleanupEligible chỉ idempotent, không cấp token mới.
- OperationStateMachine bổ sung SourceRestored -> CleanupEligible theo danh sách review, đồng bộ nhánh SourceRestored vốn đã có trong SQL; vẫn cần phiên xác minh/xác nhận mới và toàn bộ điều kiện job/file. Không thêm bất kỳ chuyển trạng thái khác.

**Test viết trước và RED/GREEN thực tế**

CleanupStateContractTests.CompletedRealBackup_ActualOperationStateIsAcceptedByProductionAuthorizationSql chạy backup I/O thật trong TemporaryWorkspace trên một volume: xác nhận IsComplete, ManifestDurable của result/job và operation thực tế BackupVerified. Test chạy chính câu SQL lấy từ source production trên catalog fixture; trước sửa Expected 1 / Actual 0, sau sửa cập nhật đúng 1 dòng và nguồn không đổi. Test không cần hoặc đọc SBM_TEST_* và không rename nguồn. Cần source checkout khi chạy test contract này để lấy đúng câu SQL, không chép một danh sách trạng thái riêng vào test.

CleanupStateContractTests.ProductionAuthorizationSql_AcceptsExactlyStateMachinePredecessorsOrIdempotentEligible chạy SQL production cho mọi giá trị OperationState, so trực tiếp OperationStateMachine.CanTransition hoặc idempotent CleanupEligible. RED: MappingCommitted expected 0 / actual 1. GREEN: mọi trạng thái khớp. OperationStateMachineTests thêm ca chấp nhận SourceRestored và từ chối MappingCommitted -> CleanupEligible; RED ca SourceRestored, GREEN sau đồng bộ.

Lệnh RED/GREEN (không đặt biến SBM_TEST_*):

```powershell
dotnet test SmartBackupMove.sln --no-restore --filter 'FullyQualifiedName~CleanupStateContractTests|FullyQualifiedName~OperationStateMachineTests' --verbosity normal
```

RED: Core 26 pass / 1 fail; Integration 0 pass / 2 fail. Ba lỗi là lỗi hành vi đúng nguyên nhân, không phải lỗi build. GREEN: Core 27 pass, Integration 2 pass, tổng 29 pass / 0 fail / 0 skip. Log: P9_REVIEW_STATE_RED.log và P9_REVIEW_STATE_GREEN.log.

**Rà SQL/điều kiện Cleanup, Recovery và Journal**

| Vị trí | Hợp đồng đã đối chiếu | Kết quả |
|---|---|---|
| SourceQuarantineService.Move.cs:100 | Operations tiền nhiệm CleanupEligible phải khớp FSM, cộng idempotence | Đã sửa và có test real backup + toàn enum SQL/FSM. |
| SqliteBackupCatalog.cs:73 | MappingCommitted -> BackupVerified sau manifest durable | Đúng; giữ nguyên. Đây là state thực tế test một volume dùng. |
| SqliteOperationJournal.RecordCleanupIntentAsync (dòng 79) | o.State=CleanupEligible ở bảng Operations; j.Status=BackupVerified, ManifestDurable=1, ScanComplete=1, không PartialManifestId ở bảng Jobs | Đúng, hai bảng/trạng thái khác nhau; không thay. Native happy path và hai ca sau intent nay chạy đạt. |
| SqliteOperationJournal.TransitionCleanupAsync | CleanupOperations CleanupIntent -> SourceQuarantined, kiểm FSM và expected state | Đúng; không thay. Native happy/crash sau rename đạt. |
| SourceQuarantineService.UndoAsync + CleanupJournal.SetUndoAsync | CleanupOperations nhận CleanupIntent/SourceQuarantined/UndoIntent; UndoIntent -> SourceRestored, đường nhận đã ghi không được đổi | Hai phía đồng bộ, không nhầm với Operations.State hoặc Jobs.Status. Không sửa; 7 QuarantineUndoTests cùng native undo/occupied/ack đạt. |
| RecoveryService Inspect/Execute | SourceRestored bỏ khỏi pending; CleanupIntent/UndoIntent có hành động xác minh/ghi nhận, SourceQuarantined có undo theo chứng cứ | Đồng bộ với lifecycle của CleanupOperations; không tự cấp CleanupEligible. Không sửa. |

Không phát hiện câu SQL khác cần sửa cùng loại. Không áp state machine forward của Operations một cách máy móc lên nhánh undo riêng của CleanupOperations. Các kiểm tra full manifest/schema1, baseline mới nhất, root/volume/NTFS, cloud/reparse/ADS/EFS/hardlink, stable handle, token một lần, bytes/hash, writer lock và không ghi đè giữ nguyên.

**Kiểm chứng native hai volume chạy lại và bật cờ**

- Root C:\SBM_Test_Src và D:\SBM_Test_Dst vẫn tồn tại, không reparse. DriveInfo báo cả C:/D: NTFS/IsReady. Trong lượt này Get-Volume không trả đối tượng MSFT_Volume, fsutil báo Access denied; không dùng hai tiện ích này làm chứng cứ. Native fixture và VerifyAsync trực tiếp kiểm identity từ handle, hai volume khác nhau và NTFS trước khi chấp nhận; tất cả native chạy thật, không Skip. Không tạo/mount/format ổ hoặc xin thêm quyền quản trị hệ thống.
- Đặt đúng SBM_TEST_SRC_ROOT=C:\SBM_Test_Src và SBM_TEST_DST_ROOT=D:\SBM_Test_Dst trong các tiến trình test. Nhóm lọc native/liên quan thêm CleanupStateContractTests: 43/43 pass, 0 fail/skip; riêng MoveTwoVolumeTests đủ 14/14 thật.
- Toàn solution khi cờ còn false: Core 111 + Integration 336 = 447/447 pass, 0 fail/skip. Chỉ sau bằng chứng này mới đổi cờ true theo yêu cầu.
- Khi đổi cờ đã cập nhật hai test cấu hình cố định false cho trạng thái mới: ProductMoveGate_IsEnabledAfterNativeTwoVolumeVerification assert true; VerifiedProductGate_MissingStoreIsRejectedWithoutCreatingAnything vẫn đòi public factory ném đúng IOException chứa catalog và tree fixture hoàn toàn không đổi. Đây là cập nhật kỳ vọng cấu hình được user cho phép bật, không xóa test và không thay kiểm tra an toàn production; các test token/negative preflight khác giữ nguyên.
- Toàn solution sau cờ true: Core 111 pass, Integration 336 pass; tổng 447 pass / 0 fail / 0 skip. Hai file TRX riêng có executed=passed, failed=notExecuted=0; Integration vẫn net10.0-windows và test TargetFramework/TargetPlatform đạt. 14 ca native tiếp tục pass sau bật.

Lệnh chứng cứ:

```powershell
$env:SBM_TEST_SRC_ROOT='C:\SBM_Test_Src'
$env:SBM_TEST_DST_ROOT='D:\SBM_Test_Dst'
$reviewFilter='FullyQualifiedName~MoveTwoVolumeTests|FullyQualifiedName~NativeRenameTests|FullyQualifiedName~QuarantineUndoTests|FullyQualifiedName~VerificationTokenTests|FullyQualifiedName~MovePreflightTests|FullyQualifiedName~MoveGateTests|FullyQualifiedName~CleanupMigrationTests|FullyQualifiedName~CleanupInspectionTests|FullyQualifiedName~CleanupStateContractTests'
dotnet test tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj --no-restore --filter $reviewFilter --logger 'trx;LogFileName=P9_REVIEW_NATIVE.trx' --results-directory TestResults/P9ReviewNative --verbosity normal
# Trước bật, rồi sau bật; log/TRX tách riêng:
dotnet test SmartBackupMove.sln --no-restore --logger 'trx;LogFilePrefix=P9_REVIEW_BEFORE_ENABLE' --results-directory TestResults/P9ReviewBeforeEnable --verbosity normal
dotnet test SmartBackupMove.sln --no-restore --logger 'trx;LogFilePrefix=P9_REVIEW_ENABLED' --results-directory TestResults/P9ReviewEnabled --verbosity normal
dotnet build SmartBackupMove.sln --no-restore --verbosity quiet
```

```text
Native/liên quan: 43 passed; 0 failed; 0 skipped. Exit 0.
Toàn suite cờ false: 447 passed; 0 failed; 0 skipped. Exit 0.
Toàn suite cờ true:  447 passed; 0 failed; 0 skipped. Exit 0.
Build succeeded. 0 Warning(s), 0 Error(s). Exit 0.
```

Logs mới: P9_REVIEW_NATIVE.log, P9_REVIEW_BEFORE_ENABLE.log, P9_REVIEW_ENABLED.log, P9_REVIEW_FINAL_BUILD.log. TRX tương ứng nằm trong TestResults/P9ReviewNative, P9ReviewBeforeEnable, P9ReviewEnabled. Logs/TestResults đều ignore khỏi Git.

Bảng native chạy lại, lấy tên/outcome trực tiếp từ TRX trước và sau bật:

| Tên test (MoveTwoVolumeTests) | Chạy thật / Skip | Sau sửa, cờ false | Sau cờ true |
|---|---|---|---|
| CancellationBeforeRename_KeepsSourceAndConsumesToken | Chạy thật hai volume | Đạt | Đạt |
| ChangedEvidence_NeverQuarantinesSource(scenario: "backup-mode") | Chạy thật hai volume | Đạt | Đạt |
| ChangedEvidence_NeverQuarantinesSource(scenario: "edited-destination") | Chạy thật hai volume | Đạt | Đạt |
| ChangedEvidence_NeverQuarantinesSource(scenario: "manifest-not-durable") | Chạy thật hai volume | Đạt | Đạt |
| ChangedEvidence_NeverQuarantinesSource(scenario: "missing-destination") | Chạy thật hai volume | Đạt | Đạt |
| ChangedEvidence_NeverQuarantinesSource(scenario: "pending-recovery") | Chạy thật hai volume | Đạt | Đạt |
| ChangedEvidence_NeverQuarantinesSource(scenario: "stale-confirmation") | Chạy thật hai volume | Đạt | Đạt |
| ChangedEvidence_NeverQuarantinesSource(scenario: "stale-index") | Chạy thật hai volume | Đạt | Đạt |
| ChangedEvidence_NeverQuarantinesSource(scenario: "swapped-source") | Chạy thật hai volume | Đạt | Đạt |
| FaultAfterRenameBeforeJournal_RecoveryOffersExplicitUndoWithoutOverwrite | Chạy thật hai volume | Đạt | Đạt |
| InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource(scenario: "cancel") | Chạy thật hai volume | Đạt | Đạt |
| InterruptionAfterDurableIntent_ExplicitlyResolvesKeptSource(scenario: "occupied") | Chạy thật hai volume | Đạt | Đạt |
| LiveSession_RejectsCompetingWriterAndParentRenameOrJunctionReplacement | Chạy thật hai volume | Đạt | Đạt |
| NativeMoveAndUndo_PreservesIdentityAndBothCopies | Chạy thật hai volume | Đạt | Đạt |
SPEC T06/T07/T12/T14/T21/T22 tương ứng bảng trên nay đạt cả trước/sau bật; bốn lỗi ở lần kiểm chứng trước đã hết và các checkpoint sau intent/sau rename được chạy thật (exception crash vẫn là mô phỏng có chủ đích, không phải kill/mất điện). Junction trong ca chặn cha vẫn là chặn tiền đề đổi/xóa cha, không tuyên bố đã thay junction thật.

**File thay đổi trong lần sửa**

- src/SmartBackupMove.Infrastructure/Cleanup/SourceQuarantineService.Move.cs: chỉ sửa danh sách state SQL.
- src/SmartBackupMove.Core/Planning/OperationStateMachine.cs: chỉ bổ sung SourceRestored -> CleanupEligible.
- src/SmartBackupMove.Core/Models/MoveModels.cs: bật cờ sau chứng cứ native, dẫn chiếu báo cáo.
- tests/SmartBackupMove.IntegrationTests/CleanupStateContractTests.cs: test mới một volume và parity SQL/FSM.
- tests/SmartBackupMove.Core.Tests/OperationStateMachineTests.cs: hai ca state nêu trên.
- tests/SmartBackupMove.IntegrationTests/MoveGateTests.cs, VerificationTokenTests.cs: kỳ vọng cấu hình đã kiểm chứng true, giữ guard thiếu kho và token.
- docs/reports/TASK_09_NATIVE_REPORT.md: giữ lịch sử, thêm kết quả sửa sau review. Không sửa README/UI hoặc báo cáo cũ khác ngoài phạm vi.

**An toàn fixture, review và giới hạn**

Sau các lượt test: C:\SBM_Test_Src có 0 entry; D:\SBM_Test_Dst có 0 entry. Fixture tự tạo/dọn đúng GUID child có marker, không agent xóa thủ công hoặc đụng dữ liệu khác. Không thay owner.json, schema/migration, manifest đã có hay bất kỳ dữ liệu thật nào.

Reviewer độc lập chỉ đọc đã rà bản sửa tối thiểu và delta cờ/test cấu hình, không có Critical/Important còn mở trong phạm vi rà. Reviewer không chạy test; kết quả ở trên là lệnh do agent chính thực chạy. Không mở UI. Một số chuỗi UI/tài liệu cũ vẫn diễn tả giai đoạn Move khóa; không sửa ngoài phạm vi lần này, radio/nút được điều kiện hóa bằng MoveFeatures. Chưa tuyên bố kiểm chứng UI trực quan, mất điện phần cứng hoặc mọi nhà cung cấp cloud/EFS.

**Git lần sửa sau review**

Bắt đầu đúng ngoại lệ: chỉ TASK_09_NATIVE_REPORT.md chưa commit; không có thay đổi khác. Remote main trước commit vẫn 365d73438dbc40cb0b09a904d6df5a49ed4fee80, trùng HEAD. Toàn bộ test cuối 0 fail/skip nên đủ điều kiện commit/push. Không force/amend/rewrite.

Commit sửa: a998eba6a76b480153200128b9ebb676470c101a — `P9: sua chuyen trang thai CleanupEligible, kiem chung native` (8 file, 324 insertions, 8 deletions).
Push sửa: `git push origin main` thành công, exit 0; output `365d734..a998eba main -> main`, remote https://github.com/i-am-vietnam/PMSaoLuuDuLieu.git.
Hash/kết quả push thực tế được cập nhật bằng commit tài liệu tiếp sau commit sửa, rồi push origin main theo yêu cầu. Hash commit tài liệu cuối được trả trong câu trả lời, không tự chứa hash của chính nó. Không force/amend/rewrite.
