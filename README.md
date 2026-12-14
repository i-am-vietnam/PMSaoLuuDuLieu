# Smart Backup & Move

Ứng dụng C# WinForms cho Windows 11 x64: xem trước chỉ đọc, sao lưu không ghi đè, giữ phiên bản, recovery có lựa chọn, khôi phục qua manifest và Move vào quarantine qua handle. Giao diện/tài liệu bằng tiếng Việt.

**P10 — hoàn thiện trạng thái UI, hiệu năng, báo cáo và hướng dẫn đóng gói.** `MoveFeatureVerified=true` sau review native P9 trên hai volume NTFS. Move là bước người dùng chọn sau job Backup đầy đủ, không tự dọn nguồn hoặc giải phóng dung lượng. Phạm vi và giới hạn nằm trong [hướng dẫn sử dụng](docs/HUONG_DAN_SU_DUNG.md).

## Build, kiểm thử và tự mở giao diện

Cần .NET SDK **10.0.401**, Windows 11 x64, các template winforms/xunit và NuGet khi restore lần đầu. Phiên bản dependency cố định trong `Directory.Packages.props` và lockfile; SQLite đi kèm gói NuGet, không cần cài SQLite hệ thống.

```powershell
cd 'C:\Users\HUYNH HAU\source\PMSaoLuDuLieu\SmartBackupMove'
dotnet restore SmartBackupMove.sln --locked-mode
dotnet build SmartBackupMove.sln -c Release --no-restore
dotnet test SmartBackupMove.sln -c Release --no-build
dotnet run --project .\src\SmartBackupMove.WinForms\SmartBackupMove.WinForms.csproj
```

Người dùng tự chạy UI; agent không mở ứng dụng hoặc thử trên dữ liệu thật. Test I/O chỉ tạo fixture tạm có marker và dọn đúng phạm vi sở hữu. IntegrationTests target `net10.0-windows`. Test native hai volume đọc `SBM_TEST_SRC_ROOT` và `SBM_TEST_DST_ROOT`; thiếu root thì Skip có lý do, không tính đạt. Dùng hai thư mục test riêng đã cấp quyền, không trỏ vào dữ liệu thật.

Kết quả P1–P9 nằm trong `docs/reports/TASK_01_REPORT.md` đến `TASK_09_NATIVE_REPORT.md`. Các bảng P9 ban đầu ghi gate false/lỗi được thay thế bởi lượt review sau sửa: `P9_REVIEW_NATIVE.log` có 43 passed; `P9_REVIEW_ENABLED.log` có Core 111 passed và Integration 336 passed, build 0 warning/error. Các log không đưa vào Git. P10 Release đã chạy Core 119 và Integration 370: tổng 489 pass, 0 fail, 0 skip, gồm 14 ca Move hai volume chạy thật. Lệnh và giới hạn bằng chứng ghi tại [TASK_10_REPORT.md](docs/reports/TASK_10_REPORT.md), không suy ra từ số lượng test có trong mã.

## Luồng sử dụng

1. Chọn nguồn/đích, bộ lọc tùy chọn rồi **Quét và xem trước**. Không tự quét lúc mở; không tạo `.smartbackup` khi preview. Đổi root/bộ lọc/chế độ làm plan hết hiệu lực.
2. Xem lỗi/cloud/xung đột và bản đích thực tế. Chỉ plan đầy đủ còn hiệu lực mới mở **Sao lưu**. Bản có thể trùng chưa đối chiếu bytes được ghi rõ, không được coi là chứng cứ dọn nguồn.
3. Bấm **Sao lưu**, đọc số file/byte và xác nhận. Staging → flush → xác minh → rename không ghi đè → mapping → manifest bền vững. Nguồn giữ nguyên; mapping riêng lẻ không đồng nghĩa job hoàn tất.
4. **Khôi phục** từ manifest vào thư mục trống riêng. Mọi đường nguồn được tái tạo kể cả nội dung dùng chung; bản đích mất/sai hash báo lỗi, không thay bằng file cùng tên.
5. Sau job Backup đầy đủ, giữ nguyên roots/bộ lọc rồi chọn **Move qua vùng cách ly** và **Dọn nguồn đã xác minh**. Chọn danh sách/quarantine và xác nhận riêng; từng file phải được đối chiếu mới qua handle. **Dung lượng ổ nguồn CHƯA được giải phóng.**
6. **Kiểm tra/đối soát kho** chỉ Inspect trước; người dùng chọn từng hành động hoặc hoàn tác quarantine. Tên gốc bị chiếm không ghi đè; có thể chọn vị trí khác trong root nguồn.

**Hủy** và đóng khi bận yêu cầu dừng an toàn bất đồng bộ; mapping đã commit được giữ. Staging/final cần đối soát không tự xóa. Recovery chờ khóa Sao lưu mới và Move. Manifest phần chỉ phục hồi phần đã commit, không cấp quyền Move. Không tự xóa WAL/SHM hoặc chỉnh manifest để ép tiếp tục.

Bảng kế hoạch dùng VirtualMode; scanner/hash/compare/copy dùng streaming và CancellationToken; tiến độ được throttle. Xuất JSON UTF-8 hoặc CSV UTF-8 BOM, chặn công thức, escape ký tự và chỉ tạo file mới ngoài hai cây. Không có xóa vĩnh viễn nguồn, mirror, ghi đè hay tự dọn bản trùng đích.

## Đóng gói Windows x64

Chọn **framework-dependent**. Máy đích cần **.NET Desktop Runtime 10 x64**; runtime không đi kèm thư mục xuất. Phiên P10 được người dùng cho phép publish thực tế vào `artifacts/` và ghi kết quả trong báo cáo. SDK cần trên máy build, không cần trên máy chỉ chạy bản đã publish.

```powershell
dotnet publish .\src\SmartBackupMove.WinForms\SmartBackupMove.WinForms.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=false -o .\artifacts\publish\win-x64
```

Phân phối toàn bộ thư mục đầu ra, bao gồm dependency/native SQLite; không chỉ chép `.exe`. Kết quả publish thực tế và thư mục gói mới xem TASK_10_REPORT.md. Không có installer hoặc cơ chế tự cài runtime. Đo hiệu năng theo cấu hình và fixture cụ thể tại [PERFORMANCE_VI.md](docs/PERFORMANCE_VI.md); không cam kết thời gian/bộ nhớ cố định trên máy khác.

## Ma trận SPEC T01–T25

“Đạt” dưới đây là bằng chứng tự động trong các báo cáo/lượt review đã chạy, không phải kiểm thử UI thủ công hoặc chứng nhận mọi thiết bị. Bảng P10 và hạn chế cuối cùng trong TASK_10_REPORT có ưu tiên khi kết quả hồi quy thay đổi.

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

## Giới hạn và tài liệu

Move chỉ hỗ trợ NTFS hai volume khác nhau; quarantine ở ngoài hai cây và cùng volume nguồn. Hard link/ADS/EFS/cloud/reparse hoặc thiếu chứng cứ giữ nguồn. Restore hỗ trợ LastWriteUtc, Archive/Hidden/ReadOnly/NotContentIndexed khi được phép; chưa bảo toàn ACL/ADS/EFS, hard link, thời gian tạo/truy cập và thư mục rỗng ngoài manifest. Không cam kết độ bền trước mọi lỗi firmware/mất điện. EFS thật, provider cloud thật, mount point, rút ổ vật lý và UI trực quan còn cần kiểm riêng.

- [Hướng dẫn sử dụng](docs/HUONG_DAN_SU_DUNG.md): preview, backup, recovery, restore, Move, undo.
- [Checklist kiểm thử thủ công](docs/KIEM_THU_THU_CONG_VI.md): các bước người dùng bấm và kết quả mong đợi; chưa chạy UI.
- [Hiệu năng](docs/PERFORMANCE_VI.md): fixture tổng hợp, cấu hình, phép đo thực tế và giới hạn.
- [SPEC](docs/SPEC_VI.md), [quy tắc an toàn](docs/SAFETY_RULES_VI.md), [kế hoạch](docs/IMPLEMENTATION_PLAN_VI.md), `docs/P1_PLAN_VI.md` đến `docs/P9_PLAN_VI.md` và [quyết định](docs/DECISIONS.md).

Core không phụ thuộc Infrastructure/UI; trạng thái bền vững dùng catalog/journal/manifest hiện có. Không thêm kho trạng thái song song. Commit/push/publish P10 thực hiện theo ngoại lệ người dùng cấp, chỉ commit khi toàn bộ test đạt.
