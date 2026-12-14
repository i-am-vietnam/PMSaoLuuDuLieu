# Đo hiệu năng và đóng gói P10

Harness console không thêm dependency: `tools/SmartBackupMove.Performance`. Chỉ dùng public API sản phẩm và sinh dữ liệu trong thư mục tạm riêng có marker. Không nhận đường dẫn nguồn/đích; không chạy Move. Nguồn, backup và restore cùng volume: kết quả không đại diện bảo vệ khi hỏng ổ hoặc hiệu năng hai ổ độc lập.

## Chạy lại

Từ thư mục `SmartBackupMove`, với .NET SDK 10 trên Windows x64:

```powershell
dotnet run --project tools/SmartBackupMove.Performance/SmartBackupMove.Performance.csproj -c Release -- --files 100000 --distinct 100 --large-bytes 4294967296 --timeout-minutes 120
```

Mặc định tạo đúng 100.000 file nhỏ, mỗi file 4.096 bytes, 100 nội dung khác nhau lặp đều (1.000 bản/nội dung), tên phân thành thư mục 1.000 file. Nếu đủ chỗ, thêm một file lớn 4 GiB được ghi toàn bộ bằng buffer 1 MiB, không dùng sparse file hay `SetLength`. Dung lượng yêu cầu bảo thủ: `3 × (smallFiles × 4096 + largeBytes) + 1 GiB`, gồm nguồn, backup, restore và khoảng dự phòng; benchmark ghi rõ dung lượng tự do và quyết định bỏ file lớn nếu thiếu. Có thể đặt `--large-bytes 0` để chạy smoke, nhưng không gọi smoke là phép đo file lớn.

JSONL được tạo mới dưới `artifacts/performance/` (Git bỏ qua). Có thể chọn một đường dẫn file mới bằng `--output`. Mỗi phase flush kết quả ngay; nếu crash/hủy, phase đã hoàn thành vẫn có bằng chứng. Ctrl+C hoặc thời hạn yêu cầu hủy token của mọi API. `finally` dọn đúng fixture, kiểm tra tên token, ranh giới temp, marker, và từ chối reparse point. Nếu marker bị đổi/mất, harness giữ lại fixture và báo lỗi, không cố xóa. Không truyền đường dẫn dữ liệu thật cho bất kỳ thao tác dọn nào.

## Ý nghĩa số đo

- `configuration`: OS, runtime, kiến trúc, CPU, số CPU logic, giới hạn bộ nhớ mà runtime thấy, dung lượng/filesystem, cấu hình Release/Debug và đường dẫn fixture. `AvailableMemoryBytes` không phải dung lượng RAM vật lý. Khi lập báo cáo chính thức, bổ sung model ổ, RAM vật lý và nguồn điện nếu cần so sánh máy.
- `measurement`: thời gian thực tế của generate, scan nguồn, scan đích, plan từ hai snapshot đã quét, backup, Recovery.Inspect và restore. Plan không quét lại; API vẫn thực hiện kiểm tra ranh giới/evidence. Backup có kiểm tra recovery nội bộ ngoài phép đo Inspect riêng.
- Bộ nhớ managed/working set lấy mẫu mỗi 250 ms có thể bỏ sót đỉnh ngắn; process lifetime peak là đỉnh toàn tiến trình, không riêng phase. AllocatedBytes là lượng cấp phát managed tích lũy trong phase, không phải lượng bộ nhớ giữ lại.
- `Progress.BytesRead/BytesCopied` là bộ đếm tiến độ API cuối cùng, không phải số byte I/O vật lý của ổ. Nếu API chưa phát event cuối, bộ đếm có thể thấp hơn lượng thực tế; restore hiện báo theo từng file. Không cộng chúng thành tổng I/O đĩa. SourceLogicalBytes là tổng bytes logic nguồn, có tính file trùng; NewContentLogicalBytes cộng chiều dài các file backup tạo mới; RestoredLogicalBytes cộng chiều dài các file báo restore thành công. Các bộ đếm logic này cũng không đo overhead verify/catalog/flush. Không xóa cache hệ điều hành; phải ghi rõ số lần chạy/cache khi so sánh.
- `backup-result`/`restore-result` phải báo complete và số file đúng trước khi kết luận round trip thành công. RestoreService tự kiểm chứng nội dung khi restore. Không suy diễn thành kiểm thử Move/hai volume.

## Kết quả thực tế

Lượt đo lại ngày 14/12/2026, bắt đầu 18:34:17 và hoàn tất 19:01:15 (UTC+7), Release, exit 0. Tất cả phase hoàn tất, không hủy/skip. Sau lượt bị ngắt ở khoảng 13.738 mapping để sửa hai truy vấn SQLite, fixture đó đã được kiểm marker/ràng buộc temp/no-reparse và dọn đúng cây. Không dùng lượt ngắt làm kết quả backup hoàn chỉnh hoặc suy ra hệ số tăng tốc.

Máy đo: AMD Ryzen 7 3750H, 4 nhân/8 luồng; WMI báo RAM 14.966.337.536 bytes (13,94 GiB); Windows NT 10.0.22000 x64; SDK 10.0.401, runtime .NET 10.0.12. Volume C: NTFS, tổng 717.153.628.160 bytes, trống 272.906.592.256 bytes lúc bắt đầu. Không xác định được model/loại ổ vật lý: Get-Partition -DriveLetter C không trả partition trong môi trường này, không suy đoán SSD/HDD. Nguồn/backup/restore cùng volume.

Fixture mới có marker: 100.000 file nhỏ × 4.096 bytes, 100 nội dung lặp đều; thêm file lớn thật 4.294.967.296 bytes. Tổng 100.001 file/4.704.567.296 bytes logic. Backup tạo 101 nội dung mới, 4.295.376.896 bytes logic, nhưng ghi đủ mapping mọi đường nguồn. IsComplete=true và ManifestDurable=true; Inspect trả 0 item, BlocksBackup=false, không lỗi.

Artifact JSONL cục bộ: artifacts/performance/P10_100000_4GiB_FINAL.jsonl; Git bỏ qua. Một lượt hoàn chỉnh sau lượt gián đoạn, không lấy trung vị; không xóa OS cache (dữ liệu mới tạo có thể còn trong cache), không coi là cold I/O. Các số sau không phải cam kết cho máy/ổ khác.

| Phase | Giây | Đỉnh managed lấy mẫu (MiB) | Đỉnh working set lấy mẫu (MiB) | Kết quả |
|---|---:|---:|---:|---|
| generate | 32.121 | 2.31 | 36.36 | Đạt |
| scan-source | 30.324 | 48.16 | 86.46 | Đạt |
| scan-destination | 0.002 | 45.51 | 85.46 | Đạt |
| plan | 130.977 | 768.44 | 770.68 | Đạt |
| backup | 867.132 | 768.52 | 870.10 | Đạt |
| recovery-inspect | 8.497 | 740.86 | 1023.25 | Đạt |
| restore | 549.392 | 932.22 | 1146.05 | Đạt |

Restore đạt IsComplete=true, AllSelectedFilesRestored=true: 100.001 file, 4.704.567.296 bytes logic, không lỗi. Mỗi file được service xác minh bytes/hash với identity ổn định; vòng round-trip độc lập so toàn cây path/bytes nằm trong suite Release đã pass. Tổng thời gian các phase 1.618,445 giây (chưa tính cleanup), đỉnh working set toàn tiến trình 1.166,31 MiB; đỉnh working set lấy mẫu cao nhất 1.146,05 MiB, managed 932,22 MiB. Đây là bộ nhớ theo số mapping và buffers, không phải đọc cả file 4 GiB vào RAM. Sau exit 0, Test-Path fixture 5bf058462ef047d0a540c7e7f0cf42dc trả False: harness đã tự dọn đúng cây có marker. SHA-256 artifact JSONL: E75D3B6C79B1D1ED3613683CA89AD1001BE15DCD010485354D3D3A8E3BAA4CAD.

## Đóng gói win-x64

Chọn framework-dependent. Máy đích cần **.NET Desktop Runtime 10 x64**, Windows x64 và các điều kiện filesystem trong hướng dẫn sử dụng. SDK chỉ cần ở máy build. Người dùng đã cho phép phiên P10 chạy publish thực tế; script chỉ tạo artifact, không cài đặt, khởi động ứng dụng hoặc đưa lên dịch vụ bên ngoài.

```powershell
./scripts/Publish-WinX64.ps1
```

Script tạo thư mục mới dưới `artifacts/publish/`, gọi `dotnet publish -c Release -r win-x64 --self-contained false`. Output gồm EXE, DLL, runtimeconfig/deps và native dependencies do SDK đóng gói. Giữ nguyên toàn bộ thư mục output khi chuyển máy; không chỉ lấy EXE. Script từ chối output đã tồn tại, không ghi đè gói cũ. Publish thực tế exit 0; gói cuối artifacts/publish/win-x64-20261214T190311-d043a72eaba445c6baee415166e3c470. Runtimeconfig yêu cầu Microsoft.NETCore.App/Microsoft.WindowsDesktop.App 10.0.0; có EXE và e_sqlite3.dll, không kèm coreclr.dll. Không chạy EXE. Script chạy restore không RID sau publish để trả lockfile về cấu hình thường; dotnet restore SmartBackupMove.sln --locked-mode đã kiểm lại exit 0.
