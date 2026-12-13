# Báo cáo Nhiệm vụ 1 — P1, mốc A

## 1. Tóm tắt đã làm

Đã đọc hai tài liệu gốc và triển khai riêng P1 trong thư mục `SmartBackupMove`. Môi trường có SDK .NET 10.0.401, template WinForms và xUnit. Không cài phần mềm hệ thống, không khởi tạo Git, commit, branch, push hoặc publish.

Đã có solution 5 project; các model bất biến; planner thuần; tên phiên bản UTC/hash/ID; policy đánh giá đầy đủ điều kiện §9.1; giao diện chỉ nạp ví dụ trong bộ nhớ. Mỗi file nguồn có một action, hai nguồn trùng dùng một bản chính và action phụ thuộc, scan thiếu khóa kế hoạch. PlanDigest SHA-256 gắn request, snapshot và action; thời gian/ID được caller truyền vào để kiểm thử xác định.

UI có nguồn/đích, chế độ Backup mặc định, bảng sáu cột, tóm tắt mới/trùng/xung đột/lỗi. Ví dụ gồm trùng khác nhánh `BaiTap.pdf`, nội dung mới, cùng tên khác nội dung. Chọn thư mục, Backup, Verify, Move, Dọn nguồn, Hủy đều khóa. ReuseExisting chỉ là dự kiến theo ContentKey mô phỏng, chưa có đối chiếu bytes hoặc mapping bền vững. Không có dịch vụ thực thi dữ liệu thật.

Đã review độc lập toàn bộ mã/tests, sửa một finding và được reviewer xác nhận. Chưa chạy UI thủ công vì P0 cấm agent tự mở cửa sổ. Kết quả build/test không thay thế việc người dùng tự mở và kiểm tra giao diện.

## 2. Danh sách file tạo mới / sửa

Tất cả đường dẫn dưới đây tương đối với `SmartBackupMove/`, đều là file mới của dự án. Hai tài liệu gốc tại thư mục cha được giữ nguyên.

```text
SmartBackupMove.sln
global.json
Directory.Build.props
.editorconfig
.gitignore
README.md
AGENTS.md
docs/SPEC_VI.md
docs/IMPLEMENTATION_PLAN_VI.md
docs/SAFETY_RULES_VI.md
docs/P1_PLAN_VI.md
docs/reports/TASK_01_REPORT.md
docs/reports/P1_RED.log
docs/reports/P1_RED_FIXTURE.log
docs/reports/P1_RED_REVIEW.log
docs/reports/P1_GREEN_CORE.log
docs/reports/P1_BUILD.log
docs/reports/P1_TEST.log
docs/reports/P1_SAFETY_REVIEW.json
src/SmartBackupMove.Core/SmartBackupMove.Core.csproj
src/SmartBackupMove.Core/Models/BackupMode.cs
src/SmartBackupMove.Core/Models/ContentKey.cs
src/SmartBackupMove.Core/Models/FileSnapshot.cs
src/SmartBackupMove.Core/Models/BackupRequest.cs
src/SmartBackupMove.Core/Models/ScanResult.cs
src/SmartBackupMove.Core/Models/BackupPlan.cs
src/SmartBackupMove.Core/Models/PlannedFileAction.cs
src/SmartBackupMove.Core/Models/CleanupEligibility.cs
src/SmartBackupMove.Core/Models/CleanupContext.cs
src/SmartBackupMove.Core/Planning/BackupPlanner.cs
src/SmartBackupMove.Core/Planning/ConflictPolicy.cs
src/SmartBackupMove.Core/Planning/CleanupPolicy.cs
src/SmartBackupMove.Infrastructure/SmartBackupMove.Infrastructure.csproj
src/SmartBackupMove.Infrastructure/Class1.cs
src/SmartBackupMove.WinForms/SmartBackupMove.WinForms.csproj
src/SmartBackupMove.WinForms/SmartBackupMove.WinForms.csproj.user
src/SmartBackupMove.WinForms/Program.cs
src/SmartBackupMove.WinForms/MainForm.cs
src/SmartBackupMove.WinForms/MainForm.Designer.cs
src/SmartBackupMove.WinForms/MainForm.resx
tests/SmartBackupMove.Core.Tests/SmartBackupMove.Core.Tests.csproj
tests/SmartBackupMove.Core.Tests/TestData.cs
tests/SmartBackupMove.Core.Tests/ContentKeyTests.cs
tests/SmartBackupMove.Core.Tests/BackupPlannerTests.cs
tests/SmartBackupMove.Core.Tests/ConflictPolicyTests.cs
tests/SmartBackupMove.Core.Tests/CleanupPolicyTests.cs
tests/SmartBackupMove.IntegrationTests/SmartBackupMove.IntegrationTests.csproj
tests/SmartBackupMove.IntegrationTests/TemporaryWorkspace.cs
tests/SmartBackupMove.IntegrationTests/TemporaryWorkspaceTests.cs
```

Template sinh `Class1.cs` rỗng ở Infrastructure, chưa có I/O. Các file mẫu `Class1.cs` của Core, `UnitTest1.cs`, `Form1.cs` và `Form1.Designer.cs` được thay bằng model/test/MainForm của P1 ngay trong dự án mới. `bin/`, `obj/` và `.csproj.user` là đầu ra/cache/cấu hình cá nhân bị `.gitignore` loại; không liệt kê từng file build.

## 3. Lệnh đã chạy và kết quả thực tế

Chạy từ thư mục dự án trên Windows, ngày 12/12/2026.

| Lệnh / bước | Kết quả thực tế |
|---|---|
| `dotnet --list-sdks` | `10.0.401 [C:\Program Files\dotnet\sdk]` |
| `dotnet new list winforms` | Có Windows Forms App, Class Library, Control Library |
| `dotnet new list xunit` | Có xUnit Test Project |
| `dotnet new sln --name SmartBackupMove --format sln` | Thành công, đúng `.sln` |
| `dotnet new classlib/winforms/xunit ... --no-restore`, `dotnet new gitignore`, `dotnet sln ... add`, `dotnet reference add ...` | Tạo đủ project và đúng reference |
| Lần `dotnet test` đầu | Chưa chạy test: restore lỗi NU1900 do không truy cập được NuGet audit. Không tính là RED |
| `dotnet restore SmartBackupMove.sln` với quyền truy cập mạng | Thành công; giữ nguyên audit và warnings-as-errors |
| Core RED, `dotnet test ...Core.Tests.csproj --no-restore --logger 'console;verbosity=normal'` | 53 ca: **1 pass, 52 fail, 0 skip**, build thành công; fail vì stub chưa trả action, chưa validate/policy/tên phiên bản. Log `P1_RED.log` |
| Core GREEN đầu | 52 pass, 1 fail do assertion so ImmutableArray theo backing array; sửa test so phần tử qua `ToArray()`, không sửa thuật toán cho lỗi assertion |
| Core GREEN sau sửa assertion | **53 pass, 0 fail, 0 skip**; log `P1_GREEN_CORE.log` lưu kết quả giai đoạn này |
| Fixture RED | **0 pass, 2 fail, 0 skip** vì workspace chưa tạo thư mục; log `P1_RED_FIXTURE.log` |
| Fixture GREEN | **2 pass, 0 fail, 0 skip**; tạo/dọn fixture có marker và từ chối dọn khi marker sai |
| Build UI lần đầu | CS8669: nullable trong `.Designer.cs` cần chỉ thị tường minh; thêm `#nullable enable` |
| Toàn solution trước review | **55 pass, 0 fail, 0 skip** |
| Regression sau review, filter `FullyQualifiedName~UnsafeDestinationPath` | RED **0 pass, 2 fail, 0 skip**, đúng lỗi `ArgumentException`; log `P1_RED_REVIEW.log` |
| `dotnet test SmartBackupMove.sln --logger 'console;verbosity=minimal'` sau sửa | **57 pass, 0 fail, 0 skip**; chi tiết bên dưới, log `P1_TEST.log` |
| `dotnet build SmartBackupMove.sln -c Debug` cuối | **Thành công, 0 warning, 0 error**; log `P1_BUILD.log` |

Output tóm tắt thực tế cuối cùng:

```text
Build succeeded.
    0 Warning(s)
    0 Error(s)

Passed! - Failed: 0, Passed: 55, Skipped: 0, Total: 55
    SmartBackupMove.Core.Tests.dll (net10.0)
Passed! - Failed: 0, Passed: 2, Skipped: 0, Total: 2
    SmartBackupMove.IntegrationTests.dll (net10.0)
```

Số ca bao gồm các dòng dữ liệu của `[Theory]`, không đồng nghĩa có 57 phương thức test.

Đã dùng `rg` kiểm tra mã `src/` và `tests/`, bỏ `bin/obj`: mã sản phẩm có **0** match cho API xóa, overwrite, `FileMode.Create` (phân biệt CreateNew), `.Wait()/.Result`, ReadAllBytes, catch rỗng, giờ hệ thống, SQLite hoặc P/Invoke. Core có **0** truy cập File/Directory. Có duy nhất `Directory.Delete(resolved, recursive: true)` tại fixture test, sau kiểm tra absolute path dưới temp, token tên thư mục, marker và reparse point; đây là ngoại lệ P0 cho fixture tự tạo. Kết quả lưu `P1_SAFETY_REVIEW.json`.

Reference đã kiểm tra: Infrastructure → Core; WinForms → Core + Infrastructure; Core không có ProjectReference. Core và Core.Tests net10.0; Infrastructure/WinForms/IntegrationTests net10.0-windows, UI bật UseWindowsForms. Bản sao SPEC khớp nội dung gốc khi bỏ qua newline cuối.

Review độc lập phát hiện normalize đường dẫn destination có thể ném lỗi trước khi khóa scan thiếu. Đã thêm hai regression trước khi sửa: scan thiếu bỏ qua normalize; snapshot đích sai trong scan đầy đủ chuyển thành plan khóa với lý do rõ, vẫn đủ action cho nguồn. Reviewer đã đọc bản sửa và xác nhận finding được giải quyết.

## 4. Bảng các ca kiểm thử SPEC §16 liên quan nhiệm vụ này

| ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do) |
|---|---|---|
| T01 | `SameContentDifferentFolders_ReusesExisting` | **Đạt ở mức planner mô phỏng**: chọn ứng viên khác nhánh theo ContentKey; chưa có byte comparer/mapping thật |
| T03 | `SamePathDifferentContent_KeepsBoth`; `SameSizeAndTimeDifferentHash_IsNotDuplicate` | **Đạt ở mức planner**: giữ tên phiên bản; size/time không làm khác hash trở thành trùng. Chưa kiểm thử hash I/O thật |
| T04 | `TwoNewSourcesSameContent_HaveOnePrimary`; `EverySourceFile_HasExactlyOneAction` | **Đạt ở mức planner**: một bản chính, phụ thuộc action ID, đủ action. Commit/mapping thật để P3/P5 |
| T16 | `IncompleteScan_BlocksPlan`; `UnsafeDestinationPath_ReturnsBlockedPlanForEverySource` | **Đạt ở mức snapshot mô phỏng**: scan thiếu hoặc snapshot đích sai khóa plan. ACL/scanner thật để P2/P3 |
| T02, T05–T15, T17–T25 | Chưa triển khai toàn bộ kịch bản SPEC tương ứng | **Chưa chạy nghiệm thu đầy đủ**: ngoài phạm vi P1; cần scanner, catalog, copy, recovery, restore hoặc native Move |

Test bổ sung của P1 đều đạt: `DefaultCleanup_IsBlocked`, `MissingAnyCondition_BlocksCleanup` (24 dòng dữ liệu), `CompleteContext_IsOnlyAnAssessment`, `Plan_IsDeterministic`, `ChangingRequest_ChangesDigest`, validation ContentKey, tên phiên bản và extension/độ dài/đường dẫn, tránh tên phiên bản bị chiếm, chọn ứng viên ordinal, thiếu ContentKey/sai length, file chặn thư mục cha, hai test TemporaryWorkspace. `DuplicateDestinationCandidates_ChoosesOrdinalPath` mới kiểm tra lựa chọn ứng viên, chưa thay thế toàn bộ T05. Các boolean policy về khác volume/hard link/metadata chưa phải bằng chứng native T17/T18.

## 5. Những điểm lệch so với SPEC và lý do

Không mở rộng sang P2–P10. Một số lựa chọn triển khai được làm rõ trong giới hạn §14.1/P1:

- `BackupPlanner` nhận thời gian và PlanId qua constructor thay vì thêm tham số vào `Build`, đúng lựa chọn P1 cho phép. Action ID sinh ổn định từ PlanId và vị trí theo thứ tự ordinal.
- Collection dùng `ImmutableArray` từ thư viện nền tảng; không thêm package cho model. `FileIdentity` là record nhỏ giữ volume/file ID. Chưa tạo `VerificationResult`, `JobProgress` và các interface chưa dùng ở P1.
- `ExistingLocationId` để null vì catalog chỉ bắt đầu ở P4; ứng viên vẫn giữ đủ đường dẫn, snapshot được gắn trong digest. Trạng thái xác minh UI luôn là chưa đối chiếu bytes.
- Nút Chọn được hiển thị nhưng disabled, ô đường dẫn chỉ đọc; FolderBrowserDialog và root thật thuộc P2. Không có handler rỗng báo thành công.
- Có thêm `docs/P1_PLAN_VI.md` và log RED/GREEN/review để lưu quyết định, tiến độ và chứng cứ TDD; không sửa nội dung hai file gốc.
- README/policy không tuyên bố đã nghiệm thu UI thực tế hoặc Move. `BackupPlan.IsExecutable` chỉ biểu diễn kế hoạch đủ dữ kiện và không có action bị chặn; P1 không có executor và mọi nút thực thi vẫn disabled.

## 6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau

- Người dùng tự chạy UI để kiểm tra bố cục, DPI/độ phân giải và ví dụ. Agent chưa mở cửa sổ và chưa kiểm tra giao diện bằng mắt.
- Chưa đọc file nguồn/đích thật, chưa có SHA-256 streaming hay byte comparison thật, PathGuard, kiểm tra identity native, quyền ACL, liên kết hoặc cloud placeholder. Không dùng P1 cho dữ liệu thật.
- Chưa có catalog, journal, manifest, backup, recovery hay restore; không có quyền dọn nguồn. Kết quả policy không phải token hoặc chứng cứ để thao tác.
- Các test P1 chứng minh quyết định trên snapshot mô phỏng, không chứng minh độ an toàn của commit/Move. Move tiếp tục khóa cho đến đủ các giai đoạn và kiểm thử hai volume theo SPEC.
- P1 đã được rà soát kỹ thuật độc lập trong phiên; vẫn cần Claude/Giang review và duyệt mốc theo quy trình tài liệu gốc. Không tự làm P2 trong phiên này.
- Sau khi P1 được duyệt, nhiệm vụ tiếp theo là P2: scanner chỉ đọc, streaming hash/byte comparer và WindowsPathGuard, với test fixture theo prompt tương ứng.

Lệnh tự mở UI từ thư mục dự án:

```powershell
dotnet run --project .\src\SmartBackupMove.WinForms\SmartBackupMove.WinForms.csproj
```
