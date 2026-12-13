# Quy tắc an toàn

## 4. Thuật ngữ và bất biến an toàn

| Thuật ngữ | Ý nghĩa |
|---|---|
| Source root | Thư mục gốc nguồn của một công việc |
| Destination root | Thư mục gốc đích, cũng là ranh giới tìm nội dung trùng |
| ContentKey | Cặp `(Length, Sha256)` của toàn bộ luồng dữ liệu chính |
| FileIdentity | Định danh volume và file ID lấy từ handle; không chỉ là chuỗi đường dẫn |
| Candidate | File có khả năng trùng theo chỉ mục, còn phải kiểm tra thực tế |
| Manifest | Bản ghi ánh xạ mỗi đường dẫn nguồn đến nội dung và bản đích thực tế |
| Journal | Nhật ký trạng thái bền vững của từng thao tác |
| Baseline | Nội dung đã biết của một đường dẫn nguồn trong lần sao lưu thành công trước |
| Quarantine | Vùng cách ly trên cùng volume nguồn, phục vụ hoàn tác sau Move |

Các bất biến bắt buộc:

1. Tên, thời gian và kích thước không đủ để kết luận hai file giống nhau.
2. Chỉ mục/cache không được tự cấp quyền dọn nguồn.
3. Mọi file nguồn, kể cả file bị bỏ qua vì trùng, đều phải có bản ghi ánh xạ.
4. Bản đích đang staging hoặc chưa xác minh không được làm chứng cứ cho nguồn khác.
5. Không sửa trực tiếp bytes của bản đích đã được manifest tham chiếu.
6. Không xóa nội dung đích theo trạng thái thiếu file ở nguồn.
7. Mọi lỗi xác minh, thiếu quyền, thiếu nhật ký bền vững hoặc không chắc định danh đều giữ nguồn.
8. Hủy hoặc đóng ứng dụng không được kích hoạt thêm thao tác dọn nguồn.
9. Dry-run chỉ đọc cây nguồn/đích; không tạo thư mục quản lý trong hai cây đó.
10. Không dọn cả thư mục nguồn theo đệ quy; chỉ xử lý từng file đã được duyệt.

## 8. Quy trình sao chép, xác minh và commit

Mỗi file mới đi qua các bước sau:

1. Kiểm tra công việc chưa bị hủy, volume đúng, nguồn/đích trong phạm vi và không qua reparse point.
2. Mở nguồn ở chế độ đọc ổn định; không chia sẻ quyền ghi hoặc xóa trong khoảng đọc. Nếu file đang được ghi hoặc không lấy được điều kiện này, đánh dấu `BusyOrChanged`.
3. Lấy định danh và metadata từ handle, đối chiếu bản kế hoạch. Nếu khác thì lập lại kế hoạch cho file, không dùng phê duyệt cũ cho nội dung khác.
4. Ghi journal `CopyIntent` bền vững, chứa OperationId và các đường dẫn dự kiến.
5. Tạo staging file duy nhất bên trong destination root, cùng volume với vị trí commit; dùng chế độ tạo mới, không ghi đè.
6. Sao chép theo buffer, tính hash bytes đọc từ nguồn; hỗ trợ hủy giữa các buffer.
7. Flush staging xuống thiết bị bằng API phù hợp, đóng writer, mở lại để đọc hash toàn bộ. [FileStream.Flush(Boolean)](https://learn.microsoft.com/en-us/dotnet/api/system.io.filestream.flush?view=net-10.0) cung cấp tùy chọn flush các buffer trung gian.
8. So sánh kích thước/hash staging với nội dung nguồn ổn định. Nguồn thay đổi, lỗi đọc hoặc hash lệch đều không được commit thành công.
9. Kiểm tra lại ranh giới và tên cuối; đổi tên staging sang tên cuối trên cùng volume bằng thao tác không ghi đè. Nếu tên bị chiếm, quay lại giải quyết xung đột.
10. Mở lại đường dẫn cuối, xác nhận đúng file và nội dung; chuyển journal sang `FileCommitted`.
11. Giao dịch SQLite ghi vị trí nội dung, ánh xạ nguồn, phiên bản và trạng thái `MappingCommitted`; chỉ lúc này mới báo file sao lưu thành công.
12. Đóng handle và phát tiến độ. Chưa có thao tác dọn nguồn ở chuỗi này.

Không dùng `File.Copy(..., overwrite: true)` cho quy trình dữ liệu chính. Không sao chép trực tiếp lên file đích đang hợp lệ. File tạm không được hiển thị như bản sao đã hoàn tất.

Đổi tên cùng volume và flush giúp giảm cửa sổ lỗi, nhưng không đồng nghĩa thiết bị lưu trữ sẽ sống sót sau mọi sự cố mất điện. Trạng thái đĩa và SQLite vẫn phải được đối soát sau crash; không cam kết tính nguyên tử cho toàn bộ công việc hay cho thao tác xuyên volume.

MVP hỗ trợ tiếp tục ở cấp file. File staging dở được bỏ riêng hoặc sao chép lại sau khi người dùng duyệt; không tiếp tục từ offset nếu chưa có thiết kế kiểm chứng từng khối.

## 9. Xác minh rồi mới cho phép dọn nguồn

### 9.1. Điều kiện để nút dọn nguồn hoạt động

Một công việc chỉ mở bước xét dọn nguồn khi lượt quét đầy đủ, kế hoạch hiện hành đã được duyệt, có manifest bền vững và không còn lỗi phục hồi chưa được đối soát. Trong một công việc hợp lệ, từng file vẫn được xét độc lập; không dùng một cờ “toàn job đã sao lưu” để bỏ qua kiểm tra từng file.

Mỗi file được chuyển vào quarantine phải đồng thời đạt các điều kiện:

- Chế độ Move đã được người dùng chọn rõ ràng; mặc định là Backup.
- Người dùng đã xác nhận danh sách cụ thể sau khi xem kết quả sao lưu.
- Bản ánh xạ của file đã commit thành công, có đường dẫn đích và ContentKey.
- Bản đích cuối tồn tại, đọc được và nằm trong đúng destination root trên đúng volume đã chọn.
- Nguồn hiện tại vẫn là đúng file đã duyệt, đúng nội dung đã sao lưu.
- Nguồn và bản đích không phải cùng FileIdentity/hard link của một file.
- Nguồn và đích nằm trên hai volume khác nhau cho chế độ Move của MVP. Sao lưu cùng volume vẫn được xem trước nhưng UI nêu rõ giới hạn bảo vệ khi ổ hỏng.
- Nguồn và đích đáp ứng phạm vi NTFS đã kiểm thử; file nguồn không có hard link bổ sung hoặc metadata chưa hỗ trợ.
- Có thể giữ handle nguồn và đích ổn định, không cho ghi/xóa đồng thời trong toàn bộ khoảng xác minh và chuyển nguồn.
- So sánh lại toàn bộ bytes nguồn–đích ngay trong phiên handle này, kèm kích thước/hash để ghi bằng chứng.
- Vùng quarantine có định danh đúng, cùng volume nguồn, không nằm trong cây dữ liệu đích, và đường dẫn nhận chưa tồn tại.
- Journal ghi được ý định chuyển nguồn trước thao tác; không có yêu cầu hủy đang chờ.

Kết quả xác minh ở lần chạy trước hoặc trước khi người dùng xem hộp thoại không đủ cho thao tác hiện tại. Khi đóng handle, bằng chứng không còn là quyền cho phép dọn ở một thời điểm khác.

### 9.2. Tránh lỗi kiểm tra xong rồi xóa nhầm

Rủi ro: ứng dụng kiểm tra `A.pdf`, đóng file; ứng dụng khác thay file ở cùng đường dẫn; lệnh xóa theo chuỗi đường dẫn xóa bản mới chưa được sao lưu.

Thiết kế bắt buộc của Move:

1. Mở nguồn với quyền đọc và quyền cần thiết cho đổi tên; chỉ cho chia sẻ đọc. Mở bản đích để đọc ổn định. Nếu xung đột handle đang có thì giữ nguồn.
2. Lấy volume/file ID và đường dẫn cuối từ handle; kiểm tra root cùng các thư mục cha, từ chối reparse point và đường dẫn thoát phạm vi.
3. So sánh bytes trên chính các handle đang giữ; ghi `CleanupIntent` kèm token xác minh dùng một lần trong phiên.
4. Đổi tên đúng file nguồn qua handle vào vùng quarantine trên cùng volume, không thay thế file nhận đã tồn tại. Lớp Windows phải giữ/kiểm soát các handle thư mục liên quan trong khoảng thao tác để tránh đổi cây cha; không chỉ kiểm tra tiền tố chuỗi một lần.
5. Ghi `SourceQuarantined`, tên gốc, vị trí mới và định danh file để hỗ trợ hoàn tác.
6. Đóng handle. Nếu báo lỗi ghi trạng thái sau đổi tên, phục hồi bằng journal và định danh; không phỏng đoán rồi thử dọn lại theo đường dẫn cũ.

Tham chiếu triển khai: [FileShare](https://learn.microsoft.com/en-us/dotnet/api/system.io.fileshare?view=net-10.0) cho kiểm soát chia sẻ; [SetFileInformationByHandle](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-setfileinformationbyhandle) cho thao tác trên handle. Cần kiểm thử Windows thực tế cho quyền, cấu trúc native, đổi tên và lỗi chia sẻ. Không thay thiết kế này bằng chuỗi `HashFile(path)` rồi `File.Delete(path)`.

Nếu chưa triển khai được hàng rào theo handle hoặc không chứng minh được điều kiện thư mục cha, nút Move phải tiếp tục bị khóa. Không có chế độ bỏ qua xác minh để ép chạy.

### 9.3. Vùng cách ly và hoàn tác

- Dùng thư mục do người dùng chọn trên cùng volume nguồn, có marker quản lý và OperationId; mặc định đề xuất thư mục cạnh source root khi có quyền.
- Không dùng staging của đích làm quarantine của nguồn, vì có thể khác volume.
- Nếu quarantine nằm trong source root, chỉ loại trừ sau khi xác minh marker đúng; không tự biến thư mục người dùng thành vùng nội bộ.
- Giữ nguyên nội dung; lưu đường dẫn gốc, hash, định danh và thời điểm chuyển trong journal.
- Hoàn tác cũng không ghi đè: vị trí gốc bị chiếm thì báo xung đột và cho chọn vị trí phục hồi khác.
- Không tự xóa quarantine khi mở ứng dụng, khi hết số ngày, hoặc khi báo job thành công.
- Không tự xóa thư mục nguồn rỗng; có thể đưa vào chức năng riêng về sau.

### 9.4. Ý nghĩa của “đã xác minh”

Đã xác minh nghĩa là bytes đã khớp trong điều kiện đọc ổn định của phiên kiểm tra. Nó không bảo đảm ổ đích sẽ không hỏng hoặc bị người dùng sửa trong tương lai. Giữ nhiều bản trên thiết bị độc lập và kiểm tra phục hồi định kỳ là việc vận hành riêng; ứng dụng không được trình bày một lần hash thành bảo đảm dữ liệu vĩnh viễn.

## 10. Đường dẫn, file đặc biệt và lỗi môi trường

| Điều kiện | Xử lý bắt buộc |
|---|---|
| Nguồn bằng đích hoặc hai root lồng nhau | Chặn trước khi quét, kể cả alias qua junction/mount point |
| Hai đường dẫn trỏ cùng file | Xác định bằng identity từ handle; không coi là bản sao độc lập |
| Ký tự Unicode/tiếng Việt | Giữ nguyên tên gốc, không tự bỏ dấu hoặc chuẩn hóa thành tên khác |
| Thư mục bật phân biệt hoa thường | MVP từ chối phạm vi có thể gây nhập nhằng; không ép so sánh ignore-case rồi gộp file |
| Reparse point, junction, symlink | Không đi theo; báo mục bị loại trừ, khóa Move nếu thuộc phạm vi cần bảo toàn |
| Hard link của nguồn | Báo riêng, không Move trong MVP |
| Cloud placeholder/offline file | Không tự hydrate, báo cần xử lý riêng |
| File có ADS hoặc EFS | Báo ngoài phạm vi bảo toàn; không Move |
| File đang bị khóa/đang ghi | Bỏ thao tác file với lỗi rõ ràng; cần quét lại trước lần chạy tiếp |
| Ổ bị rút/đổi ký tự ổ | Kiểm tra VolumeId; dừng job, không dùng ổ mới chỉ vì cùng chữ cái |
| Hết dung lượng | Giữ nguồn, không công nhận staging; báo dung lượng thiếu và file đang dở |
| File lớn hơn giới hạn của đích | Báo không hỗ trợ trước khi chép; ví dụ giới hạn của FAT32 phải được kiểm tra |
| Tên quá dài/tên không hợp lệ | Báo rõ hoặc áp dụng quy tắc rút gọn đã đặc tả, không âm thầm mất mục |
| Đường dẫn tương đối chứa `..`, rooted path, device path bất thường | Từ chối khi đọc manifest hoặc tạo kế hoạch |
| Người khác thêm file vào đích giữa chừng | Kiểm tra lại ngay lúc tạo/commit; không ghi đè |
| Không mở được SQLite/journal | Không bắt đầu ghi dữ liệu hoặc dọn nguồn |

Không dùng so sánh `StartsWith(root)` đơn thuần để kiểm tra nằm trong thư mục; `C:\Kho2` không nằm trong `C:\Kho`. Chuẩn hóa có ranh giới phân cách, kiểm tra đường dẫn thực và identity, đồng thời kiểm tra lại sát thao tác ghi.


## Quy tắc thực hiện và báo cáo

Quy tắc bắt buộc mọi phiên (không cần hỏi lại):
1. Chỉ làm đúng nhiệm vụ được giao trong phiên này. Không làm trước nhiệm vụ sau.
   Không sửa code ngoài phạm vi trừ khi cần để build; nếu sửa, ghi lý do vào báo cáo.
2. KHÔNG thao tác dữ liệu thật của người dùng. Không quét/ghi/đổi tên/xóa trên các ổ
   ngoài thư mục test tạm do test tự tạo (có marker). Không tự chạy app trên dữ liệu thật.
3. Không ghi đè: cấm File.Copy(..., true), File.Move(..., true), FileMode.Create trên
   file đích đang có, Directory.Delete(..., recursive: true) trên dữ liệu người dùng.
   Ngoại lệ duy nhất: fixture test dọn đúng thư mục tạm mà chính nó tạo và đã xác nhận marker.
4. Không có đường code nào xóa vĩnh viễn file nguồn. Move (chỉ ở Nhiệm vụ 9) = đổi tên
   qua handle vào quarantine cùng volume.
5. Timestamp/tên/kích thước không bao giờ là bằng chứng trùng nội dung. Trùng = cùng
   (Length, SHA-256) VÀ đối chiếu bytes trước khi dùng làm chứng cứ.
6. Thiếu chứng cứ -> giữ nguồn, báo lỗi rõ. Không "nuốt" exception rồi báo thành công.
7. TDD: viết test trước, chạy thấy test fail đúng lý do hành vi (không phải lỗi build),
   rồi mới cài đặt. Test I/O chỉ dùng fixture tự sinh trong thư mục tạm.
8. I/O không chạy trên UI thread; dùng async + IProgress<T> + CancellationToken.
   Không .Wait()/.Result trên UI thread.
9. Mã dùng tên tiếng Anh; chuỗi UI, README, docs, báo cáo bằng tiếng Việt.
10. Không thêm dependency nếu nhiệm vụ không yêu cầu. Không commit, branch, push, publish.
11. Không tự mở cửa sổ ứng dụng; người dùng tự chạy UI.

Kết thúc phiên, BẮT BUỘC tạo/ghi file SmartBackupMove\docs\reports\TASK_XX_REPORT.md
(XX = số nhiệm vụ, ví dụ TASK_01_REPORT.md) bằng tiếng Việt, gồm đúng các mục:
  1. Tóm tắt đã làm.
  2. Danh sách file tạo mới / sửa (đường dẫn tương đối).
  3. Lệnh đã chạy và kết quả THỰC TẾ (dán output tóm tắt của dotnet build / dotnet test:
     số test pass/fail/skip). Không được ghi "pass" nếu chưa chạy.
  4. Bảng các ca kiểm thử SPEC §16 (T01..T25) liên quan nhiệm vụ này:
     ID | Tên test trong code | Đạt / Thất bại / Chưa chạy (lý do).
  5. Những điểm lệch so với SPEC và lý do.
  6. Rủi ro, câu hỏi còn mở, việc để nhiệm vụ sau.
Sau đó in nội dung báo cáo ra màn hình.

