# Smart Backup & Move — Mô tả, kế hoạch triển khai và prompt khởi tạo

**Nền tảng:** Windows, C#, WinForms.  
**Ngôn ngữ giao diện và tài liệu:** Tiếng Việt.  
**Ngày lập:** 12/12/2026.  
**Trạng thái:** Đặc tả đề xuất để triển khai; chưa phải phần mềm đã được kiểm thử.  
**Phạm vi của lần bàn giao này:** Chỉ tạo tài liệu Markdown. Không quét, sao chép, đổi tên hoặc xóa dữ liệu thực tế.

## 1. Bối cảnh và kết quả cần đạt

Người dùng lưu cùng nội dung ở nhiều thư mục có tên và cấp lồng nhau khác nhau. Nếu chỉ ghép các đường dẫn tương đối, phần mềm có thể coi file đã được lưu là file mới và sao chép thêm một bản.

Ví dụ từ hình minh họa trong cuộc trò chuyện:

```text
Nguồn: D:\ThuMucUSB2\Đã học\BaiTap.pdf
Đích:  G:\Ổ D\MucRon\Đã học\BaiTap.pdf
```

Khi nội dung giống nhau, ứng dụng phải nhận ra file đã có trong cây đích dù đường dẫn tương đối khác nhau. Nếu tên cũng khác nhưng nội dung giống, kết quả vẫn là trùng nội dung. Nếu tên giống nhưng nội dung khác, phải giữ được cả hai nội dung.

Smart Backup & Move giúp người dùng:

1. Chọn cây nguồn và cây đích, quét và xem kế hoạch trước khi thực hiện.
2. Chỉ thêm những nội dung chưa tồn tại trong toàn bộ cây đích được chọn.
3. Ghi nhận nguồn gốc của từng file để vẫn tra cứu và khôi phục được cấu trúc nguồn.
4. Lưu thay đổi thành phiên bản mới, giữ dữ liệu cũ khi có xung đột.
5. Chỉ cho phép dọn từng file nguồn sau khi chứng minh có bản đích tương ứng còn đọc được và đúng nội dung.
6. Có nhật ký phục hồi khi ứng dụng bị đóng, hết dung lượng hoặc ổ đĩa bị ngắt.

Phần đọc được từ cuộc trò chuyện cũ gồm câu hỏi của người dùng và ảnh tham chiếu; các câu trả lời cũ chỉ hiện ký hiệu tham chiếu. Những quyết định bổ sung dưới đây là đề xuất kỹ thuật của tài liệu, không được xem là thỏa thuận đã có trong phần hội thoại không đọc được.

## 2. Những quyết định mặc định

| Hạng mục | Quyết định cho bản đầu tiên |
|---|---|
| Chế độ khởi động | Xem trước; không tự chạy khi mở ứng dụng |
| Phạm vi chống trùng | Toàn bộ cây đích được người dùng chọn, ở mọi cấp thư mục |
| Nhận diện nội dung | Kích thước + SHA-256 toàn file; đối chiếu từng byte khi xác nhận ứng viên trùng |
| File mới | Giữ đường dẫn tương đối của nguồn nếu chưa bị chiếm |
| File đã có nội dung | Tái sử dụng bản đích đã xác minh, lưu ánh xạ; không tạo thêm bản vật lý |
| Cùng đường dẫn, khác nội dung | Giữ cả hai; tên mới có hậu tố phiên bản và mã định danh |
| Nguồn bị thay đổi | Đánh dấu cần quét lại; không dọn nguồn |
| Dữ liệu cũ ở đích | Không tự dọn trùng, không tự xóa, không tự sửa tên |
| Move an toàn | Sao lưu → xác minh → xác nhận → chuyển nguồn vào vùng cách ly cùng ổ nguồn |
| Xóa vĩnh viễn | Chưa triển khai trong MVP; không tự xóa vùng cách ly |
| Nền tảng ưu tiên | Windows 11 x64; .NET 10 LTS; WinForms |
| Hệ thống file | NTFS cục bộ cho quy trình Move được chứng nhận; ổ rời NTFS phải qua cùng kiểm thử |
| exFAT/FAT32, mạng, đám mây | Chỉ xem trước/sao lưu khi vượt kiểm tra tương thích; khóa Move trong MVP |
| Dữ liệu quản lý | SQLite cho chỉ mục/nhật ký; xuất manifest JSON để di chuyển và phục hồi |

Chọn .NET 10 LTS theo [chính sách hỗ trợ chính thức của .NET](https://dotnet.microsoft.com/en-us/platform/support/policy). Khi khởi tạo, kiểm tra SDK thực tế; không tự đổi sang framework khác nếu thiếu SDK.

### 2.1. Vì sao chọn cách này

| Cách tiếp cận | Lợi ích | Giới hạn | Quyết định |
|---|---|---|---|
| So sánh cùng đường dẫn tương đối | Đơn giản, dễ duyệt bằng Explorer | Không giải quyết file giống nhau trong cây khác tên | Không dùng làm tiêu chí chống trùng |
| Thư mục đích thông thường + chỉ mục nội dung + manifest | Nhận ra nội dung ở mọi vị trí, vẫn mở trực tiếp file đích | Cần manifest để tái tạo đầy đủ cấu trúc nguồn | Chọn cho MVP |
| Kho đối tượng hoàn toàn theo hash | Chống trùng và quản lý phiên bản nhất quán | Người dùng cần phần mềm khôi phục để duyệt theo cấu trúc quen thuộc | Để xem xét về sau |

Ứng dụng chống tạo thêm bản nội dung trùng trong các thao tác do nó quản lý. Nó không hứa làm cho cây đích có sẵn hết mọi file trùng; những bản trùng đã tồn tại chỉ được báo cáo.

## 3. Phạm vi và giới hạn dữ liệu

### 3.1. Có trong MVP

- Quét đệ quy nguồn/đích do người dùng chọn; lập chỉ mục toàn cây đích.
- Nhận diện cùng nội dung khác tên, khác phần mở rộng, khác thư mục.
- Chống trùng giữa các file nguồn trong cùng lần chạy.
- Sao lưu gia tăng theo nội dung: bỏ qua nội dung đã có, thêm nội dung mới/thay đổi.
- Giữ các phiên bản khác nội dung và lưu lịch sử ánh xạ.
- Xem trước, sao lưu, xác minh, xuất báo cáo, hủy an toàn.
- Khôi phục một file hoặc cây đường dẫn từ manifest, kể cả file đã được tái sử dụng ở vị trí khác.
- Move qua vùng cách ly sau khi đủ điều kiện, được xây dựng ở giai đoạn cuối.

### 3.2. Chưa có trong MVP

- Đồng bộ hai chiều, mirror hoặc tự xóa đích khi nguồn mất file.
- Nén, mã hóa kho, chống trùng từng khối, phân tích ảnh giống nhau về mặt thị giác.
- Dọn trùng toàn ổ đĩa, tự thay file bằng hard link hoặc symbolic link.
- Sao lưu nhất quán cơ sở dữ liệu đang chạy, VSS, tác vụ chạy nền theo lịch.
- Bảo toàn ACL/owner/audit đầy đủ; NTFS alternate data streams; EFS; liên kết đặc biệt.
- Tự nâng quyền, tự sửa quyền truy cập, tự tải cloud placeholder.
- Xóa vĩnh viễn nguồn hoặc tự động hết hạn vùng cách ly.

MVP cam kết bảo toàn luồng dữ liệu chính của file thông thường và ghi lại tên, đường dẫn, kích thước, thời gian sửa UTC, thuộc tính đã hỗ trợ. File có ADS, EFS hoặc đặc tính chưa hỗ trợ phải hiển thị riêng và khóa Move. Không được coi hash của luồng chính là bằng chứng đã sao lưu toàn bộ một file có nhiều luồng.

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

## 5. Các chế độ và luồng sử dụng

### 5.1. Xem trước

Người dùng chọn nguồn, đích và bộ lọc. Ứng dụng kiểm tra ranh giới đường dẫn, quét, tính hash cần thiết rồi trình bày kế hoạch. Có thể lưu báo cáo vào vị trí người dùng chỉ định; cache tạm nằm trong thư mục dữ liệu ứng dụng. Việc lưu báo cáo phải được tách khỏi ý nghĩa “không ghi vào nguồn/đích” của dry-run.

### 5.2. Sao lưu

Ứng dụng thực hiện bản kế hoạch đã duyệt, nhưng kiểm tra lại điều kiện từng file tại thời điểm chạy. Nội dung mới đi qua staging, xác minh và commit. Nội dung đã có được tái sử dụng sau xác minh. Nguồn giữ nguyên.

### 5.3. Move an toàn

Được mở sau khi toàn bộ hàng rào an toàn đã triển khai và kiểm thử. Người dùng xem riêng danh sách file đủ điều kiện, xác nhận số file và vị trí vùng cách ly. Ứng dụng xác minh lại từng cặp nguồn–đích rồi chuyển đúng file nguồn vào quarantine cùng volume.

“Đã chuyển vào vùng cách ly” nghĩa là file đã rời vị trí nguồn ban đầu và còn một bản có thể hoàn tác trên ổ nguồn. Bước này chưa giải phóng dung lượng ổ nguồn. Ứng dụng phải nói rõ điều đó trong UI; không báo “đã giải phóng” bằng tổng dung lượng logic.

Nếu cần giải phóng dung lượng thực sự, người dùng phải có bước xóa vĩnh viễn riêng trong một phiên bản sau; bước đó cần đặc tả, xác nhận và kiểm thử riêng. Không gọi Recycle Bin là bảo đảm luôn có thể khôi phục, đặc biệt với ổ rời hoặc đường dẫn mạng.

```mermaid
flowchart TD
    A[Chọn nguồn và đích] --> B[Kiểm tra ranh giới và khả năng hỗ trợ]
    B --> C[Quét toàn cây và lập kế hoạch]
    C --> D[Người dùng duyệt]
    D --> E[Sao lưu mới hoặc xác minh bản đã có]
    E --> F[Commit file và manifest]
    F --> G{Chọn Move và đủ điều kiện?}
    G -->|Không| H[Giữ nguồn]
    G -->|Có| I[Xác nhận danh sách dọn nguồn]
    I --> J[Khóa và xác minh lại từng cặp]
    J --> K{Tất cả kiểm tra của file đạt?}
    K -->|Không| H
    K -->|Có| L[Chuyển đúng file vào quarantine]
    L --> M[Ghi kết quả và đường dẫn hoàn tác]
```

## 6. Chống trùng nội dung toàn cây

### 6.1. Ranh giới tìm kiếm

Với đích `G:\Kho`, xét mọi file hợp lệ bên dưới `G:\Kho`, kể cả file ở nhánh khác với nguồn. Không tự tìm ngoài đích đã chọn.

Loại trừ các vùng nội bộ `.smartbackup\staging`, cơ sở dữ liệu, journal, báo cáo nội bộ và quarantine. Các bản phiên bản đã commit nằm trong cây đích vẫn được lập chỉ mục như file dữ liệu bình thường. Vùng nội bộ chỉ được loại trừ khi có marker quản lý hợp lệ; nếu tên `.smartbackup` đã thuộc dữ liệu người dùng, dừng và yêu cầu đổi vị trí quản lý, không ghi đè.

### 6.2. Trình tự nhận diện

1. Liệt kê metadata đích bằng streaming; lỗi truy cập phải được ghi lại theo thư mục/file.
2. Gom ứng viên theo kích thước. Kích thước khác nhau chắc chắn không trùng luồng chính.
3. Tính SHA-256 toàn file theo luồng, không nạp toàn file vào RAM. Hash từng phần, nếu có tối ưu về sau, chỉ dùng để loại ứng viên.
4. Tra cứu `ContentKey`. Một key có thể có nhiều vị trí đích; lưu danh sách vị trí, không ép một đường dẫn duy nhất.
5. Mở lại ứng viên còn tồn tại, xác nhận định danh và đọc đối chiếu toàn bộ bytes với nguồn trong phiên đọc ổn định trước khi xác nhận trùng.
6. Chọn một bản đích hợp lệ theo thứ tự ổn định: bản đã quản lý và còn hợp lệ, sau đó đường dẫn tương đối sắp xếp nhất quán.
7. Ghi ánh xạ của nguồn đến bản đích được chọn và lý do `ReuseExisting`.

SHA-256 là dấu vân tay thực dụng, không phải chứng minh toán học rằng mọi đầu vào khác nhau đều có hash khác. Đối chiếu bytes khi xác nhận trùng giúp không biến giả định đó thành quyết định mất dữ liệu.

### 6.3. Chống trùng ngay trong cùng công việc

Khi hai file nguồn mới có cùng nội dung, chỉ định một hành động tạo bản đích chính; những hành động còn lại phụ thuộc vào kết quả đó. Chỉ chuyển sang `ReuseCommitted` sau khi bản chính đã commit và xác minh. Bản chính lỗi thì các file phụ thuộc chưa được xem là đã sao lưu.

MVP chạy một luồng commit theo đích và khóa công việc ghi đồng thời vào cùng kho. Nếu mở song song về sau, phải có reservation theo ContentKey và giao dịch để không tạo hai bản giống nhau vì chạy đua.

### 6.4. Những trường hợp phải giải thích trong báo cáo

| Tình huống | Kết quả |
|---|---|
| Khác thư mục, cùng nội dung | Tái sử dụng bản đích; không sao chép thêm |
| Khác tên/phần mở rộng, cùng nội dung | Tái sử dụng; giữ tên nguồn trong manifest |
| Cùng tên, khác nội dung | Tạo phiên bản riêng; không kết luận file nào “đúng hơn” |
| Cùng kích thước/thời gian, khác bytes | Hai nội dung khác nhau |
| File rỗng ở nhiều đường dẫn | Có thể dùng chung nội dung rỗng; vẫn có đủ ánh xạ từng đường dẫn |
| Đích đã có nhiều bản trùng | Báo số bản và chọn bản hợp lệ; không tự xóa các bản còn lại |
| Ứng viên trong chỉ mục đã mất/hỏng | Vô hiệu hóa bản ghi, tìm ứng viên khác hoặc sao lưu mới |
| Có vùng đích không đọc được | Kế hoạch mang trạng thái không đầy đủ; không khẳng định chống trùng toàn cây đã hoàn tất |

Khi quét nguồn hoặc đích không đầy đủ, mặc định khóa thực thi và Move. Có thể cho người dùng chọn lại phạm vi nhỏ hơn để có một công việc mới đầy đủ; không âm thầm bỏ qua lỗi rồi báo thành công.

## 7. Quy tắc cập nhật an toàn

### 7.1. Nhận diện thay đổi

Đường dẫn tương đối chỉ xác định một vị trí logic của nguồn trong một `SourceRootId`; nó không quyết định nội dung trùng. File ID hỗ trợ phát hiện đổi tên trong một volume, nhưng không dùng như định danh nội dung xuyên ổ và không tự suy luận chắc chắn từ ID đã lưu quá lâu.

| Baseline của nguồn | Nguồn hiện tại | Bản đích tham chiếu | Hành động |
|---|---|---|---|
| Chưa có | Nội dung đã tồn tại ở nơi khác trong đích | Đọc được, xác minh đạt | Tạo ánh xạ, tái sử dụng |
| Chưa có | Nội dung mới | Đường dẫn dự kiến trống | Sao lưu mới |
| Có | Bằng baseline | Bằng baseline | Bỏ qua ghi dữ liệu, cập nhật lần kiểm tra |
| Có | Khác baseline | Vẫn bằng baseline | Lưu phiên bản mới, giữ bản cũ |
| Có | Khác hoặc bằng baseline | Đích đã bị sửa bên ngoài | Xung đột; giữ tất cả, yêu cầu quyết định rõ ràng |
| Có | Mất khỏi nguồn | Đích còn | Giữ đích và lịch sử; không mirror |
| Không đủ chứng cứ | Bất kỳ | Bất kỳ | Không tự ghi đè, không cho dọn nguồn |

Thời gian sửa UTC giúp hiển thị và ưu tiên kiểm tra; “mới hơn” không tự cấp quyền ghi đè. Cache theo kích thước/thời gian chỉ là gợi ý tăng tốc. Trước tái sử dụng để dọn nguồn, luôn đọc lại dữ liệu thực tế.

### 7.2. Đặt tên phiên bản

Giữ tên gốc nếu đường dẫn đích chưa tồn tại. Khi đã có nội dung khác, tạo dạng:

```text
BaiTap.__v_20261212T083000Z_a1b2c3d4_7f921e.pdf
```

Thời gian dùng UTC; đoạn hash chỉ để dễ nhận biết; mã bổ sung chống trùng tên. Hệ thống vẫn phải tạo file theo chế độ không ghi đè và xử lý xung đột tên. Không coi tiền tố hash là duy nhất. Nếu tên quá dài, rút gọn phần tên gốc, giữ phần mở rộng khi khả thi, ghi tên đầy đủ vào manifest; nếu vẫn không hợp lệ thì báo lỗi.

MVP không thay thế file đích tại chỗ. “Cập nhật” là commit bản nội dung mới rồi cập nhật con trỏ logic trong manifest bằng giao dịch. Các ánh xạ đang dùng nội dung cũ vẫn trỏ vào bản cũ.

Nếu sau này bổ sung thay thế tại chỗ, phải lưu và xác minh bản cũ, cập nhật mọi tham chiếu, kiểm tra baseline và phục hồi được khi crash. [File.Replace](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.replace?view=net-10.0) là API thay thế có hỗ trợ bản sao dự phòng, nhưng một lệnh gọi không tạo ra giao dịch chung với SQLite và không tự giải quyết các điều kiện trên.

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

## 11. Manifest, chỉ mục và nhật ký phục hồi

### 11.1. Bố trí đích

```text
<DestinationRoot>/
  <các thư mục và file người dùng đã có>
  <file mới và các phiên bản đã commit>
  .smartbackup/
    owner.json
    catalog.db
    staging/
    manifests/
      <JobId>.json
```

Dry-run chưa tạo cây này. Chỉ tạo khi người dùng thực thi Backup, sau khi kiểm tra marker và quyền. Nếu destination root đang có vùng quản lý không tương thích, dừng với thông báo rõ ràng.

### 11.2. Các bảng tối thiểu

| Bảng | Các trường chính |
|---|---|
| Jobs | JobId, PlanId, PlanDigest, SourceRootId, DestinationRootId, Mode, Status, ScanComplete, CreatedUtc |
| Roots | RootId, DisplayPath, VolumeId, RootFileId, FileSystem, Capabilities |
| ContentLocations | LocationId, Length, Sha256, DestinationRelativePath, VolumeId, FileId, VerifiedUtc, State |
| SourceMappings | MappingId, JobId, SourceRootId, SourceRelativePath, SourceFileId, Length, Sha256, LocationId, OriginalMetadata, PreviousMappingId |
| Operations | OperationId, JobId, SourceRelativePath, Action, State, StagingRelativePath, FinalRelativePath, ExpectedIdentity, ErrorCode |
| CleanupOperations | OperationId, MappingId, OriginalRelativePath, QuarantinePath, SourceIdentity, State, ConfirmedUtc, VerifiedUtc |

Tạo index cho `(Length, Sha256)` và đường dẫn/identity theo root. Không đặt UNIQUE trên ContentKey của ContentLocations, vì cây đích có thể có nhiều file trùng đã tồn tại. Ràng buộc “chỉ tạo một bản mới trong cùng công việc” nằm ở planner/reservation của ứng dụng.

Mọi khóa ngoại từ SourceMappings phải trỏ một location đã commit. Không lưu hash của file đọc dở. Giao dịch cập nhật ánh xạ và trạng thái công việc phải rõ ràng; không giả định giao dịch SQLite bao gồm thao tác đổi tên trên hệ thống file.

### 11.3. Manifest xuất được

Manifest JSON UTF-8 có SchemaVersion, JobId, root identity, chế độ, thời điểm UTC, kết quả quét, danh sách mappings và các lỗi. Mỗi mapping lưu tên/đường dẫn nguồn gốc, ContentKey, vị trí đích thực tế và trạng thái xác minh. Không lưu nội dung file hoặc thông tin đăng nhập.

Ghi manifest qua file tạm rồi công bố bằng đổi tên; thất bại xuất manifest phải hiện rõ và khóa bước dọn nguồn cho đến khi có bản bền vững. Có thể xây dựng lại chỉ mục nội dung bằng quét đích, nhưng không thể suy ra lại mọi tên nguồn đã chống trùng nếu mất cả manifest và catalog.

### 11.4. Trạng thái và phục hồi

```text
Planned
  -> CopyIntent -> Copying -> StagingVerified
  -> FileCommitted -> MappingCommitted -> BackupVerified
  -> CleanupEligible -> CleanupIntent -> SourceQuarantined

Nhánh tái sử dụng:
Planned -> ExistingVerified -> MappingCommitted -> BackupVerified

Nhánh dừng:
NeedsRescan | Conflict | Failed | Cancelled | NeedsRecovery
```

`CleanupEligible` là kết quả đánh giá, không phải token cho phép tái sử dụng sau khởi động lại. `CleanupIntent` cũng không có nghĩa được tự dọn tiếp khi phục hồi.

| Điểm gián đoạn | Phục hồi |
|---|---|
| Đang ghi staging | Đánh dấu dở; không có mapping thành công; giữ nguồn |
| Staging đã xác minh, chưa commit | Xác minh lại rồi cho người dùng tiếp tục hoặc bỏ staging |
| File cuối đã có, SQLite chưa ghi | Đối soát OperationId, identity và hash; nhận lại file hoặc đánh dấu mồ côi, không xóa mù |
| Catalog có mapping nhưng file đích mất | Vô hiệu hóa location; giữ/khôi phục nguồn nếu còn; báo thiếu bản sao |
| CleanupIntent đã ghi, nguồn còn ở chỗ cũ | Chưa dọn; yêu cầu xác minh và xác nhận mới |
| Đã vào quarantine, chưa ghi thành công | Tìm theo OperationId/identity, ghi nhận hiện trạng và cung cấp hoàn tác |
| Cả nguồn và quarantine đều khác dự kiến | Dừng để kiểm tra; không tiếp tục thao tác theo suy đoán |

Khi mở lại ứng dụng, chỉ tự kiểm tra phục hồi. Không tự sao chép, đổi tên hoặc dọn nguồn theo công việc cũ.

## 12. Khôi phục để kiểm chứng giá trị bản sao lưu

Chống trùng khác đường dẫn chỉ hữu ích khi vẫn phục hồi đúng cấu trúc. Vì vậy chức năng restore là tiêu chí nghiệm thu của MVP trước khi bật Move.

1. Người dùng chọn manifest và một thư mục phục hồi riêng.
2. Xác thực schema, các đường dẫn tương đối, location và ContentKey; manifest được xem là dữ liệu không đáng tin khi đọc lại.
3. Xem trước số file/byte, các mục thiếu và xung đột tên.
4. Với mỗi mapping, đọc bản đích thực tế, sao chép sang đường dẫn nguồn tương đối trong restore root qua staging, xác minh rồi commit không ghi đè.
5. Nếu ba tên nguồn cùng trỏ một nội dung, restore tạo đủ ba file theo cấu trúc nguồn đã chọn.
6. Thư mục phục hồi phải tách khỏi nguồn/đích đang hoạt động; không tự restore đè vào nguồn thật.

Không dùng tên đường dẫn trong manifest để thoát restore root. Nếu phiên bản nội dung bị mất, báo mapping bị ảnh hưởng; không tự thay bằng một file chỉ cùng tên.

## 13. Giao diện WinForms đề xuất

Màn hình chính gồm ô chọn nguồn, đích, chế độ, bộ lọc; các nút “Quét và xem trước”, “Sao lưu”, “Xác minh lại”, “Dọn nguồn đã xác minh”, “Hủy”; bảng kế hoạch và vùng tiến độ.

```text
Nguồn: [................................] [Chọn]
Đích:  [................................] [Chọn]
Chế độ: (o) Sao lưu   ( ) Move qua vùng cách ly

[Quét và xem trước] [Sao lưu] [Xác minh lại] [Dọn nguồn đã xác minh] [Hủy]

Nguồn | Bản đích thực tế | Hành động | Lý do | Xác minh | Dọn nguồn
...

Đã duyệt: ... | Mới: ... | Trùng nội dung: ... | Xung đột: ... | Lỗi: ...
Tiến độ giai đoạn: ...    Byte đã đọc: ...    Byte đã chép: ...
```

Trạng thái hướng đến người dùng: “Nội dung đã có ở thư mục khác”, “Sẽ sao lưu mới”, “Giữ cả hai phiên bản”, “Cần quét lại”, “Chưa đủ điều kiện dọn nguồn”, “Đã chuyển vào vùng cách ly”. Không gộp các trạng thái này thành một chữ “Skip”.

Hộp xác nhận Move phải hiển thị nguồn/đích, volume, số file được chọn, tổng dung lượng logic, thư mục quarantine và lưu ý dung lượng chưa được giải phóng. Chỉ cho xác nhận một kế hoạch hiện hành; đổi root/bộ lọc làm mất hiệu lực phê duyệt.

Các tác vụ I/O chạy ngoài luồng UI; báo tiến độ bằng `IProgress<T>` và `CancellationToken`. Mọi cập nhật control đi qua cơ chế marshaling an toàn, theo [hướng dẫn WinForms về truy cập control từ luồng khác](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/controls/how-to-make-thread-safe-calls). Không dùng `.Wait()`/`.Result` trên UI thread, không tắt kiểm tra truy cập chéo luồng để che lỗi.

Với khoảng 100.000 file trở lên, dùng bảng ảo hóa/phân trang, cập nhật tiến độ có giới hạn tần suất. Không tạo một Task cho mỗi file hoặc append mọi dòng vào TextBox không giới hạn.

## 14. Kiến trúc và cây thư mục dự án

Giữ ba project sản phẩm, hai project kiểm thử. Core chứa quy tắc; Infrastructure chứa I/O/SQLite/Windows; WinForms điều phối UI. Không cần plugin framework, message broker, ORM hoặc service chạy nền trong MVP.

```text
SmartBackupMove/
  SmartBackupMove.sln
  global.json
  Directory.Build.props
  .editorconfig
  .gitignore
  README.md
  AGENTS.md
  docs/
    SPEC_VI.md
    IMPLEMENTATION_PLAN_VI.md
    SAFETY_RULES_VI.md
  src/
    SmartBackupMove.Core/
      SmartBackupMove.Core.csproj
      Models/
        BackupMode.cs
        ContentKey.cs
        FileSnapshot.cs
        BackupRequest.cs
        ScanResult.cs
        BackupPlan.cs
        PlannedFileAction.cs
        VerificationResult.cs
        CleanupEligibility.cs
        JobProgress.cs
      Abstractions/
        IFileScanner.cs
        IContentHasher.cs
        IByteComparer.cs
        IPathGuard.cs
        IBackupCatalog.cs
        IOperationJournal.cs
      Planning/
        BackupPlanner.cs
        ConflictPolicy.cs
        CleanupPolicy.cs
      Execution/
        BackupExecutor.cs
        RestoreService.cs
    SmartBackupMove.Infrastructure/
      SmartBackupMove.Infrastructure.csproj
      FileSystem/
        FileScanner.cs
        Sha256ContentHasher.cs
        StreamingByteComparer.cs
        WindowsPathGuard.cs
        SafeCopyService.cs
      Persistence/
        SqliteBackupCatalog.cs
        SqliteOperationJournal.cs
        ManifestStore.cs
      Recovery/
        RecoveryService.cs
      Windows/
        StableFileSession.cs
        SourceQuarantineService.cs
    SmartBackupMove.WinForms/
      SmartBackupMove.WinForms.csproj
      Program.cs
      MainForm.cs
      MainForm.Designer.cs
      MainForm.resx
  tests/
    SmartBackupMove.Core.Tests/
      SmartBackupMove.Core.Tests.csproj
      BackupPlannerTests.cs
      ConflictPolicyTests.cs
      CleanupPolicyTests.cs
    SmartBackupMove.IntegrationTests/
      SmartBackupMove.IntegrationTests.csproj
      FileScannerTests.cs
      SafeCopyTests.cs
      CatalogRecoveryTests.cs
      RestoreTests.cs
      SourceQuarantineTests.cs
      TemporaryWorkspace.cs
```

Đây là cây đích theo các giai đoạn; không tạo sẵn mọi class rỗng. Prompt ở mục 18 chỉ tạo lát cắt đầu tiên chạy được.

Core dùng `net10.0`; Infrastructure, WinForms và IntegrationTests dùng `net10.0-windows` khi cần API Windows. WinForms bật `UseWindowsForms`. Bật nullable và implicit usings. `global.json` ghi đúng SDK 10 đã được kiểm tra trên máy phát triển; không đưa một số patch giả định vào tài liệu.

Ưu tiên thư viện chuẩn cho hash, file, JSON và task. Dùng `Microsoft.Data.Sqlite` trực tiếp khi đến bước lưu trữ. Kiểm thử dùng xUnit và runner tương thích đã xác minh khi triển khai. Không thêm dependency chỉ để dựng bộ khung.

### 14.1. Hợp đồng dữ liệu chính

Các trường dưới đây là yêu cầu tối thiểu; khi triển khai có thể tách thành record nhỏ nhưng không được bỏ thông tin an toàn.

| Kiểu | Trường tối thiểu |
|---|---|
| ContentKey | long Length, string Sha256Hex |
| FileSnapshot | RootId, RelativePath, VolumeId, FileId, Length, LastWriteUtc, Attributes, ContentKey?, SupportedForMove |
| BackupRequest | SourceRoot, DestinationRoot, Mode, Filters |
| ScanResult | Files, Errors, Exclusions, IsComplete, RootIdentity |
| BackupPlan | PlanId, PlanDigest, Request, Actions, ScanComplete, CreatedUtc |
| PlannedFileAction | ActionId, Source, Kind, TargetRelativePath?, ExistingLocationId?, DependsOnActionId?, Reason |
| VerificationResult | OperationId, SourceIdentity, DestinationIdentity, ContentKey, BytesEqual, VerifiedUtc, Error? |
| CleanupEligibility | MappingId, Eligible, Reasons, RequiresFreshVerification |
| JobProgress | Phase, FilesCompleted, FilesTotal?, BytesRead, BytesCopied, CurrentRelativePath? |

`ActionKind` tối thiểu: `CopyNew`, `ReuseExisting`, `ReusePlanned`, `KeepBothVersion`, `Conflict`, `Blocked`. Kết quả thực thi và trạng thái kế hoạch là hai khái niệm riêng; một hành động dự kiến không được coi là thành công.

Chữ ký định hướng để giữ các nhiệm vụ nhất quán:

```csharp
Task<ScanResult> ScanAsync(string root, CancellationToken cancellationToken);
Task<ContentKey> ComputeAsync(Stream stream, CancellationToken cancellationToken);
Task<bool> AreEqualAsync(Stream source, Stream destination, CancellationToken cancellationToken);
BackupPlan Build(BackupRequest request, ScanResult source, ScanResult destination);
CleanupEligibility Evaluate(CleanupContext context);
Task<ExecutionResult> ExecuteAsync(BackupPlan plan, IProgress<JobProgress> progress, CancellationToken cancellationToken);
Task<RestoreResult> RestoreAsync(RestoreRequest request, IProgress<JobProgress> progress, CancellationToken cancellationToken);
```

Các phương thức trên thuộc lần lượt IFileScanner, IContentHasher, IByteComparer, BackupPlanner, CleanupPolicy, BackupExecutor và RestoreService. `CleanupContext` tổng hợp điều kiện ở mục 9.1; `ExecutionResult` trả trạng thái và lỗi từng action; `RestoreRequest` chứa manifest, phiên bản và restore root; `RestoreResult` trả các mapping đã phục hồi/thất bại. Token xác minh cho Move chỉ do `StableFileSession` đang sống cấp, không deserialize từ JSON hoặc tự tạo từ UI.

## 15. Kế hoạch triển khai chi tiết

**Mục tiêu:** Có ứng dụng WinForms xem trước và sao lưu chống trùng toàn cây; hoàn thành khả năng khôi phục và các kiểm thử an toàn trước khi bật Move.  
**Kiến trúc:** Core quyết định hành động; Infrastructure thực thi và lưu trạng thái; WinForms trình bày kế hoạch và nhận xác nhận.  
**Công nghệ:** C#, .NET 10, WinForms, SHA-256, System.Text.Json, Microsoft.Data.Sqlite, xUnit.  
**Đặc tả:** Mục 1–14 trong chính tài liệu này.  
**Cách thực hiện:** Làm từng nhiệm vụ, kiểm thử đúng hành vi rồi mới chuyển bước. Có thể dùng kỹ năng executing-plans/subagent-driven-development nếu môi trường hỗ trợ và phù hợp; tài liệu này không cho phép tự commit, push hoặc thao tác dữ liệu người dùng.

Ràng buộc xuyên suốt: không ghi đè dữ liệu, không tự dọn nguồn, dry-run không ghi nguồn/đích, không suy ra bằng nhau từ timestamp, chưa đủ chứng cứ thì giữ nguồn. Các kiểm thử I/O chỉ dùng dữ liệu tự sinh trong thư mục thử nghiệm có marker; mọi fixture tự dọn phải xác nhận đúng thư mục do test tạo.

Năm nhóm phải được chú ý khi review: đường dẫn alias/reparse; thay file giữa kiểm tra và thao tác; chỉ mục cũ; crash giữa filesystem và SQLite; đặc tính file chưa được sao lưu. Mỗi nhóm có nhiệm vụ và ca kiểm thử tương ứng dưới đây.

### Nhiệm vụ 1 — Bộ khung và kế hoạch mô phỏng chạy được

**File:** Các file cấu hình gốc; ba `.csproj` sản phẩm; hai `.csproj` kiểm thử; `Program.cs`, bộ `MainForm.*`; các model cơ bản; `BackupPlanner.cs`; `ConflictPolicy.cs`; `CleanupPolicy.cs`; `BackupPlannerTests.cs`; `ConflictPolicyTests.cs`; `CleanupPolicyTests.cs`; tài liệu trong `docs/`.

**Đầu vào/đầu ra:** Nhận snapshot mô phỏng có ContentKey; `BackupPlanner.Build(...)` trả kế hoạch xác định được, không truy cập filesystem. `CleanupPolicy.Evaluate(...)` trả các lý do bị khóa. Chưa có BackupExecutor hoạt động.

- [ ] Kiểm tra .NET SDK 10 và template WinForms; nếu thiếu thì báo đúng thành phần thiếu, không tự cài toàn hệ thống.
- [ ] Tạo solution, reference theo `WinForms -> Core + Infrastructure`, `Infrastructure -> Core`; project test tham chiếu phần cần kiểm tra. Không tạo liên kết ngược vào UI.
- [ ] Viết test `SameContentDifferentFolders_ReusesExisting`: nguồn và đích khác thư mục, cùng ContentKey đã xác minh trong fixture → một `ReuseExisting`, không `CopyNew`.
- [ ] Viết test `SamePathDifferentContent_KeepsBoth`: khác ContentKey → `KeepBothVersion`, không overwrite.
- [ ] Viết test `SameSizeAndTimeDifferentHash_IsNotDuplicate`: không tái sử dụng.
- [ ] Viết test `TwoNewSourcesSameContent_HaveOnePrimary`: một `CopyNew`, một `ReusePlanned` phụ thuộc action đầu.
- [ ] Viết test `DefaultCleanup_IsBlocked`: chưa có chứng cứ phiên ổn định → `Eligible=false`.
- [ ] Chạy nhóm test để thấy thất bại đúng vì hành vi chưa có; không chấp nhận lỗi restore/build làm bằng chứng test hành vi thất bại.
- [ ] Viết planner tối thiểu và UI chỉ có nút “Nạp ví dụ và xem kế hoạch”; dữ liệu mẫu ở bộ nhớ.
- [ ] UI hiển thị đủ ba tình huống: trùng khác thư mục, nội dung mới, xung đột nội dung. Các nút thực thi/Move chưa được bật hoặc nối với dịch vụ thật.
- [ ] Chạy build và toàn bộ test; ghi số test, kết quả thực tế và các chức năng chưa có trong README.

**Nghiệm thu:** Mở UI được khi người dùng tự chạy; ví dụ tạo đúng kế hoạch; không quét ổ thật, không tạo kho đích, không có đường gọi xóa nguồn.

### Nhiệm vụ 2 — Scanner, hash và kiểm tra ranh giới

**File:** `IFileScanner.cs`, `IContentHasher.cs`, `IByteComparer.cs`, `IPathGuard.cs`; các file tương ứng trong `Infrastructure/FileSystem/`; `FileScannerTests.cs` và các test đường dẫn/hash.

**Đầu vào/đầu ra:** `ScanAsync(...)` trả ScanResult có lỗi và IsComplete; `ComputeAsync(...)` xử lý stream; `AreEqualAsync(...)` đối chiếu bytes. PathGuard kiểm tra root trước khi scanner đi vào cây.

- [ ] Viết test trên fixture cho tên tiếng Việt, file rỗng, khác hash nhưng cùng size/time, nhánh đích khác đường dẫn nguồn.
- [ ] Viết test `NestedRoots_AreRejected`, `PrefixSibling_IsNotChild`, `Junction_IsNotFollowed`, `UnreadableBranch_MakesScanIncomplete`.
- [ ] Kiểm thử file bị khóa và hủy giữa đọc: trả trạng thái rõ ràng, không lưu hash dở.
- [ ] Cài đặt liệt kê streaming, lấy identity và đọc có giới hạn bộ nhớ; một số ít luồng I/O, mặc định một luồng sao chép về sau.
- [ ] Chạy test và xác nhận dry-run không thay đổi danh sách file, kích thước hoặc bytes trong hai root fixture; cache chỉ ở vùng ứng dụng/test riêng.
- [ ] Nối nút quét với root người dùng tự chọn khi sử dụng ứng dụng; không tự quét lúc khởi động.

**Nghiệm thu:** Có báo cáo quét đầy đủ/không đầy đủ chính xác; không lặp vô hạn qua liên kết; hủy không làm UI treo.

### Nhiệm vụ 3 — Chỉ mục và planner dùng dữ liệu thực đã quét

**File:** `BackupPlanner.cs`, `ConflictPolicy.cs`, `BackupPlan.cs`, `PlannedFileAction.cs`; test tương ứng.

**Đầu vào/đầu ra:** Planner nhận ScanResult của cả hai cây, trả action và quan hệ phụ thuộc; phase xác nhận ứng viên gọi byte comparer trước khi action được thực thi như tái sử dụng thành công.

- [ ] Viết test cho trùng tên khác thư mục, khác tên cùng nội dung, nhiều bản đích trùng, nhiều file nguồn trùng trong một job.
- [ ] Viết test `IncompleteScan_BlocksExecution`, `StagingFile_IsNeverReuseTarget`, `MissingCandidate_DoesNotAuthorizeCleanup`.
- [ ] Cài đặt bảng tra ContentKey → danh sách location; chọn location theo thứ tự ổn định và tạo tên phiên bản không ghi đè.
- [ ] Gắn PlanId/PlanDigest với request và action; thay root/bộ lọc làm mất hiệu lực xác nhận cũ.
- [ ] Hiển thị lý do từng action bằng tiếng Việt; tách byte nội dung mới, byte cần đọc để xác minh và byte đã có, không cộng sai “dung lượng tiết kiệm”.
- [ ] Chạy toàn bộ test Core và test tích hợp scanner → planner trên fixture.

**Nghiệm thu:** Tình huống `D:\ThuMucUSB2\Đã học\BaiTap.pdf` và `G:\Ổ D\MucRon\Đã học\BaiTap.pdf` có bytes giống nhau tạo tái sử dụng dù đường dẫn tương đối khác.

### Nhiệm vụ 4 — Catalog, manifest và nhật ký bền vững

**File:** `IBackupCatalog.cs`, `IOperationJournal.cs`, `SqliteBackupCatalog.cs`, `SqliteOperationJournal.cs`, `ManifestStore.cs`, `CatalogRecoveryTests.cs`.

**Đầu vào/đầu ra:** Catalog lưu các entity ở mục 11, giao dịch ánh xạ; journal ghi intent trước side effect; ManifestStore xuất/đọc schema version 1.

- [ ] Thêm Microsoft.Data.Sqlite phiên bản tương thích sau khi xác minh nguồn chính thức, khóa dependency và ghi lại quyết định.
- [ ] Viết test giao dịch thất bại không để lại mapping trỏ location chưa commit.
- [ ] Viết test nhiều location chung ContentKey vẫn hợp lệ; schema mới không tự phá schema cũ.
- [ ] Viết test manifest giữ đủ mọi đường dẫn nguồn khi dùng chung một bản nội dung.
- [ ] Viết test từ chối manifest có `..`, đường dẫn tuyệt đối, schema không hỗ trợ hoặc field bắt buộc bị thiếu.
- [ ] Cài đặt marker sở hữu kho và kiểm tra tên `.smartbackup` bị chiếm; không tự ghi đè.
- [ ] Chạy test với lỗi ghi manifest/journal giả lập: công việc không được mở bước dọn nguồn.

**Nghiệm thu:** Đóng/mở lại vẫn đọc được kế hoạch/kết quả; manifest độc lập đủ thông tin để restore; mất chỉ mục không được biến thành lý do xóa dữ liệu.

### Nhiệm vụ 5 — Sao lưu qua staging, xác minh và commit

**File:** `SafeCopyService.cs`, `BackupExecutor.cs`, các model kết quả; `SafeCopyTests.cs`.

**Đầu vào/đầu ra:** `ExecuteAsync(...)` chỉ ghi nội dung mới/phiên bản và mappings; không nhận quyền dọn nguồn. Kết quả từng action nêu thành công, lỗi, hủy hoặc cần quét lại.

- [ ] Viết test đích đã có nội dung khác vẫn nguyên bytes; phiên bản mới chỉ xuất hiện khi xác minh đạt.
- [ ] Viết test sửa nguồn trước thực thi → `NeedsRescan`; nguồn đang ghi → giữ nguồn và báo lỗi.
- [ ] Viết test lỗi đọc/ghi, hash staging lệch, hết dung lượng giả lập, tên cuối bị chiếm, hủy khi đang chép.
- [ ] Thực hiện chuỗi mục 8, flush và mở lại kiểm tra; commit không ghi đè.
- [ ] Viết test ứng viên trùng có hash fixture giống nhưng bytes khác → không tái sử dụng; điều này kiểm tra không tin hash/cache một cách mù quáng.
- [ ] Chỉ thêm location vào tập có thể tái sử dụng sau commit; kiểm thử action phụ thuộc khi bản chính lỗi.
- [ ] Chạy nhóm SafeCopy và toàn bộ test; đo bộ nhớ không tăng theo kích thước toàn file.

**Nghiệm thu:** Sao lưu không thay đổi bytes nguồn; mọi file được báo thành công đều có bản cuối đọc được và mapping đã commit.

### Nhiệm vụ 6 — Phiên bản, baseline và sửa đổi bên ngoài

**File:** `ConflictPolicy.cs`, `BackupPlanner.cs`, phần lưu lịch sử của catalog; test chính sách và tích hợp.

**Đầu vào/đầu ra:** Nhận mapping trước và trạng thái hiện tại; trả quyết định giữ bản, tạo phiên bản hoặc xung đột theo bảng mục 7.

- [ ] Viết test nguồn đổi/đích nguyên → phiên bản mới, bản cũ và mọi mapping cũ vẫn đọc được.
- [ ] Viết test đích bị sửa bên ngoài → conflict; timestamp nguồn mới hơn không làm mất conflict.
- [ ] Viết test nguồn mất file → đích giữ nguyên; nguồn đổi tên có cùng nội dung → tái sử dụng, thêm mapping mới.
- [ ] Cài đặt cập nhật con trỏ logic sau commit bằng giao dịch; không cập nhật ánh xạ trước khi file mới tồn tại.
- [ ] Chạy test với nhiều SourceRootId có cùng relative path để bảo đảm không gộp lịch sử nhầm nguồn.

**Nghiệm thu:** Chạy sao lưu nhiều lần không nhân đôi nội dung đã có; không có đường ghi đè ngầm và không tự dọn phiên bản cũ.

### Nhiệm vụ 7 — Phục hồi sau gián đoạn và hủy

**File:** `RecoveryService.cs`, `CatalogRecoveryTests.cs`, phần xử lý lifecycle trong MainForm.

**Đầu vào/đầu ra:** Recovery đọc Operations/CleanupOperations và hiện trạng file; trả danh sách cần đối soát, không tự tiếp tục dọn nguồn.

- [ ] Chèn lỗi tại từng điểm bảng mục 11.4; chạy lại để kiểm tra trạng thái sau khởi động.
- [ ] Kiểm thử crash sau rename trước mapping commit: nhận lại đúng file hoặc báo mồ côi, không chép/xóa mù.
- [ ] Kiểm thử ổ đích đổi ký tự hoặc volume không khớp: yêu cầu chọn lại đúng kho; không ghi vào ổ thay thế.
- [ ] Kiểm thử đóng cửa sổ khi job đang chạy: yêu cầu hủy, chờ điểm dừng an toàn và lưu trạng thái; không chặn UI bằng Wait.
- [ ] Cài đặt màn hình báo công việc chưa hoàn tất và hành động kiểm tra/tiếp tục do người dùng chọn.

**Nghiệm thu:** Mọi điểm dừng đều giải thích được file nào còn nguồn, staging, đích hoặc quarantine; restart không kích hoạt dọn nguồn.

### Nhiệm vụ 8 — Restore qua manifest

**File:** `RestoreService.cs`, `RestoreTests.cs`, UI phục hồi tối thiểu.

**Đầu vào/đầu ra:** `RestoreAsync(...)` nhận manifest/phiên bản và restore root riêng; trả kết quả từng mapping.

- [ ] Viết test hai đường dẫn nguồn dùng chung nội dung → phục hồi đủ hai đường dẫn với bytes đúng.
- [ ] Viết test bản đích thiếu hoặc hash sai → không báo phục hồi thành công.
- [ ] Viết test traversal, reparse trong restore root và file nhận đã tồn tại → không thoát root, không ghi đè.
- [ ] Dùng cơ chế staging/verify/commit; giữ metadata đã hỗ trợ ở dạng tốt nhất và báo phần không giữ được.
- [ ] Chạy vòng khép kín fixture: sao lưu → đóng/mở ứng dụng dịch vụ → restore → so sánh toàn bộ đường dẫn và bytes.

**Nghiệm thu:** Có thể dựng lại cấu trúc nguồn khi các nội dung được tái sử dụng nằm rải rác ở cây đích khác tên.

### Nhiệm vụ 9 — Move vào quarantine với bằng chứng mới

**File:** `CleanupPolicy.cs`, `CleanupEligibility.cs`, `StableFileSession.cs`, `SourceQuarantineService.cs`, `SourceQuarantineTests.cs`, UI xác nhận.

**Đầu vào/đầu ra:** Policy chỉ đánh giá điều kiện; service lấy session ổn định, xác minh mới và đổi tên qua handle. Không có API xóa vĩnh viễn công khai.

- [ ] Viết test mặc định khóa, Backup mode khóa, scan thiếu khóa, manifest chưa bền vững khóa, xác nhận cũ khóa.
- [ ] Viết test chỉ mục cũ, bản đích mất/đổi bytes, nguồn bị thay ở cùng đường dẫn → nguồn hiện tại không bị dọn.
- [ ] Viết test same identity, cùng volume, ADS/EFS, hard link, reparse và thiếu quyền → Move bị chặn đúng lý do.
- [ ] Kiểm thử native trên Windows với nguồn/đích NTFS khác volume và fixture do test tự tạo: writer cạnh tranh không được chen vào phiên; rename/quarantine đúng identity.
- [ ] Kiểm thử đổi thư mục cha/alias trong thời điểm thao tác: hoặc ngăn được hoặc fail-closed, không đổi tên file ngoài phạm vi.
- [ ] Viết test hủy trước rename giữ nguyên nguồn; crash sau rename đối soát được bằng OperationId/identity.
- [ ] Viết test hoàn tác khi đường dẫn gốc bị chiếm → không ghi đè.
- [ ] Chỉ bật UI Move nếu tất cả kiểm thử an toàn bắt buộc có bằng chứng chạy thành công trên cấu hình hỗ trợ.

**Nghiệm thu:** Không có trường hợp “đọc hash rồi xóa theo path”; file rời nguồn phải còn bản đích đã xác minh và bản quarantine để hoàn tác. Không báo giải phóng dung lượng.

Nếu máy kiểm thử chỉ có một volume, vẫn chạy test policy và backup; test tích hợp hai volume được đánh dấu rõ là chưa chạy và Move tiếp tục bị khóa. Không tự tạo/mount/format ổ, không dùng thư mục dữ liệu thật để lấp chỗ trống kiểm thử.

### Nhiệm vụ 10 — Hoàn thiện UI, hiệu năng và đóng gói

**File:** MainForm và các form phụ thực sự cần thiết; README; hướng dẫn vận hành; cấu hình publish.

- [ ] Kiểm thử nút bấm theo trạng thái, kế hoạch hết hiệu lực và đóng ứng dụng khi đang chạy.
- [ ] Thử fixture tổng hợp khoảng 100.000 file, file dung lượng lớn và nhiều nội dung trùng; ghi cấu hình máy cùng thời gian/bộ nhớ, không hứa tốc độ cố định.
- [ ] Kiểm tra bảng ảo hóa/phân trang, tiến độ có giới hạn tần suất và hỗ trợ hủy trong các vòng đọc dài.
- [ ] Xuất báo cáo UTF-8; CSV phải escape đúng và vô hiệu hóa công thức khi ô bắt đầu bằng ký tự có thể được ứng dụng bảng tính diễn giải.
- [ ] Build Release, chạy toàn bộ test phù hợp Windows, kiểm thử vòng backup/restore và các kịch bản lỗi.
- [ ] Publish `win-x64` theo chế độ đã chọn, ghi rõ có cần .NET Desktop Runtime hay không; kiểm thử gói ở môi trường sạch.
- [ ] Ghi rõ các loại filesystem được hỗ trợ, ca chưa chạy, quy trình phục hồi và cách tìm manifest/quarantine.

**Nghiệm thu:** Người dùng có thể tự xem trước, sao lưu và phục hồi bằng hướng dẫn; mọi hạn chế của Move được hiển thị đúng, không chỉ nằm trong log.

## 16. Ma trận kiểm thử bắt buộc

| ID | Tình huống | Kết quả phải quan sát | Nhiệm vụ |
|---|---|---|---|
| T01 | Cùng bytes, khác toàn bộ nhánh thư mục | Không chép thêm, có mapping cho nguồn | 1, 3 |
| T02 | Khác tên/đuôi, cùng bytes | Nhận trùng nội dung | 3 |
| T03 | Cùng tên/size/time, khác bytes | Giữ hai nội dung | 1, 2, 6 |
| T04 | Hai nguồn mới cùng nội dung | Một bản mới, hai mappings; phụ thuộc an toàn | 3, 5 |
| T05 | Đích đã có nhiều bản trùng | Báo cáo; không xóa bản cũ | 3 |
| T06 | Nguồn bị sửa sau kế hoạch | Cần quét lại, không Move | 5, 9 |
| T07 | Ứng viên trùng bị xóa/hỏng | Không tin cache; giữ nguồn | 3, 5, 9 |
| T08 | Đích bị sửa ngoài ứng dụng | Conflict; không tự thay thế | 6 |
| T09 | Hết dung lượng/lỗi staging | Không commit thành công; nguồn nguyên | 5 |
| T10 | Rút ổ/đổi ký tự ổ | Dừng, kiểm tra đúng volume | 7 |
| T11 | Crash ở từng bước commit | Đối soát được; không tự dọn nguồn | 7 |
| T12 | Hủy giữa chép/xác minh | Không dọn file chưa đủ điều kiện | 5, 7, 9 |
| T13 | Root bằng nhau/lồng nhau/alias | Chặn | 2 |
| T14 | Junction/symlink/đổi cha | Không thoát ranh giới | 2, 8, 9 |
| T15 | Unicode, file rỗng, đường dẫn dài | Đúng bytes/tên hoặc lỗi rõ ràng | 2, 5 |
| T16 | Không đọc được một nhánh | Scan không đầy đủ, khóa thực thi/Move | 2, 3 |
| T17 | Same file identity/hard link | Không coi là bản sao độc lập để Move | 2, 9 |
| T18 | ADS/EFS/cloud placeholder | Báo giới hạn, không Move | 2, 9 |
| T19 | Manifest hỏng hoặc traversal | Từ chối an toàn | 4, 8 |
| T20 | Restore nội dung dùng chung | Khôi phục đủ mọi đường dẫn nguồn | 8 |
| T21 | Crash sau chuyển quarantine | Nhận đúng hiện trạng; hoàn tác được | 7, 9 |
| T22 | File mới chiếm đường dẫn gốc | Hoàn tác không ghi đè | 9 |
| T23 | Chạy lại cùng dữ liệu | Không tạo thêm nội dung trùng | 5, 6 |
| T24 | Hai ứng dụng ghi cùng kho | Một writer; bản còn lại bị từ chối rõ ràng | 4, 5 |
| T25 | Dry-run trên fixture | Nguồn/đích không có thay đổi cấu trúc hoặc bytes | 2 |

Những dòng chưa chạy phải báo “chưa chạy” cùng lý do, không được tính là pass. Test mock không thay thế chứng cứ native đối với hàng rào theo handle.

## 17. Tiêu chí bàn giao theo mốc

| Mốc | Được phép làm | Điều kiện qua mốc |
|---|---|---|
| A — Bộ khung | UI và dữ liệu mô phỏng | Build/test đạt, không có thực thi dữ liệu thật |
| B — Xem trước | Quét root do người dùng chọn | Chống trùng toàn cây đúng, báo quét thiếu đúng |
| C — Sao lưu | Thêm nội dung/phiên bản, giữ nguồn | Staging, verify, manifest và recovery đạt |
| D — Phục hồi | Restore sang root riêng | Đủ mọi đường dẫn và bytes theo manifest |
| E — Move an toàn | Chuyển từng nguồn vào quarantine | Kiểm thử native hai volume đạt và xác nhận mới |

Không nhảy từ mốc A sang Move chỉ để có nút hoạt động. Nếu hết thời gian ở một mốc, bàn giao đúng khả năng đã kiểm chứng và giữ phần chưa đạt ở trạng thái khóa.

## 18. Prompt cho Codex khởi tạo thư mục và các file đầu tiên

Sao chép toàn bộ khối dưới đây vào một phiên Codex mới. Đính kèm tài liệu này hoặc đặt nó trong workspace rồi chỉ rõ vị trí. Prompt chỉ yêu cầu thực hiện Nhiệm vụ 1; những nhiệm vụ còn lại là định hướng cho các phiên tiếp theo.

```text
Bạn hãy khởi tạo dự án Smart Backup & Move bằng C# WinForms cho Windows.

Đọc tài liệu Smart_Backup_Move_Mo_ta_Ke_hoach_Prompt_Codex.md được đính kèm
hoặc nằm trong workspace. Đây là đặc tả và kế hoạch chính của dự án.
Lần này hãy hoàn thành Nhiệm vụ 1 và mốc A, chưa thực hiện Nhiệm vụ 2–10.

Thực hiện ngay trong phạm vi sau, không cần hỏi lại các lựa chọn đã nêu:

1. Kiểm tra thư mục hiện tại, hướng dẫn AGENTS.md có hiệu lực và .NET SDK
   đã cài. Chỉ đọc thông tin cần thiết; không quét các ổ dữ liệu người dùng.
   Nếu thiếu SDK 10 hoặc template cần thiết, báo chính xác thành phần thiếu.
   Không tự cài phần mềm toàn hệ thống hay đổi phiên bản framework.

2. Tạo thư mục con SmartBackupMove tại thư mục làm việc hiện tại.
   Nếu đã có thư mục đó, kiểm tra trước: tiếp tục phần tương thích, giữ mọi
   file hiện có; không ghi đè hoặc xóa để làm lại. Báo rõ xung đột thật sự.

3. Dùng .NET 10 LTS, Core net10.0, Infrastructure và WinForms
   net10.0-windows; WinForms bật UseWindowsForms. Ghi global.json bằng
   phiên bản SDK 10 thực tế đã kiểm tra. Bật nullable và implicit usings.
   Tạo solution định dạng .sln để khớp tài liệu.

4. Tạo các file cấu hình gốc, README.md, AGENTS.md, ba project sản phẩm
   và hai project kiểm thử theo mục 14. Chỉ tạo model/class cần dùng trong
   Nhiệm vụ 1; không tạo trước hàng loạt class rỗng.
   Reference: Infrastructure -> Core; WinForms -> Core + Infrastructure.
   Core không phụ thuộc WinForms hoặc Infrastructure.

5. Tạo docs/SPEC_VI.md, docs/IMPLEMENTATION_PLAN_VI.md,
   docs/SAFETY_RULES_VI.md từ nội dung tài liệu, giữ nguyên các quy tắc
   chống trùng, cập nhật, xác minh, quarantine, restore và giới hạn Move.
   Ghi README bằng tiếng Việt với cách build, test và mở UI.
   AGENTS.md phải ghi: không thao tác dữ liệu thật; không ghi đè;
   chưa xác minh thì không được dọn nguồn; không tự commit/push;
   kiểm thử chỉ dùng fixture tự sinh; dry-run không ghi vào nguồn/đích.

6. Cài đặt ContentKey, FileSnapshot, BackupRequest, ScanResult,
   BackupPlan, PlannedFileAction, CleanupEligibility và các kiểu tối thiểu
   cần cho planner. Dùng tên tiếng Anh cho mã, tiếng Việt cho nội dung UI.
   Planner là hàm thuần, nhận snapshot mô phỏng có ContentKey và trả action.
   Không truy cập filesystem từ planner.

7. Viết test trước cho năm hành vi:
   - Khác cây thư mục nhưng cùng nội dung -> ReuseExisting.
   - Cùng đường dẫn nhưng khác nội dung -> KeepBothVersion.
   - Cùng size/time nhưng khác hash -> không nhận là trùng.
   - Hai file nguồn mới cùng nội dung -> một CopyNew và một ReusePlanned
     phụ thuộc action chính, chưa công nhận sao lưu thành công.
   - Mặc định chưa có phiên xác minh hợp lệ -> không đủ điều kiện dọn nguồn.
   Chạy để thấy lỗi hành vi đúng rồi triển khai tối thiểu cho pass.
   Nếu không restore được dependency, báo hạn chế; không nói test đã pass.

8. Tạo MainForm có ô nguồn, đích, chọn chế độ, bảng kế hoạch và vùng trạng thái.
   Có nút “Nạp ví dụ và xem kế hoạch” dùng dữ liệu trong bộ nhớ.
   Ví dụ gồm file cùng nội dung khác nhánh, file mới và xung đột khác nội dung.
   Các chuỗi đường dẫn ví dụ chỉ là dữ liệu hiển thị; không mở/quét chúng.
   Backup, Verify và Move thật chưa được nối dịch vụ và phải bị vô hiệu hóa.
   Không để handler trống báo thành công hoặc throw NotImplementedException
   khi người dùng bấm một nút đang được bật.

9. Chưa thêm SQLite, scanner filesystem hoặc native Windows API nếu chưa
   cần cho lát cắt này. Không có File.Delete, Directory.Delete đệ quy,
   overwrite=true hoặc quy trình tự chạy trên dữ liệu thật.
   Không tự mở cửa sổ ứng dụng; để người dùng chủ động chạy UI.

10. Chạy build và test phù hợp để kiểm chứng. Chỉ sửa lỗi thuộc phạm vi này.
    Cuối cùng báo: đường dẫn dự án, các file chính đã tạo, kết quả kiểm tra
    thực tế, cách mở UI và các nhiệm vụ tiếp theo chưa thực hiện.
    Không tạo commit, branch, push hoặc publish.

Các bất biến thiết kế cần bảo toàn ngay từ bộ khung:
- Nhận diện nội dung trên toàn cây đích, không buộc cùng relative path.
- Timestamp và tên file không phải bằng chứng trùng nội dung.
- Mọi đường dẫn nguồn cần mapping, kể cả khi dùng lại cùng một bản đích.
- Cập nhật mặc định giữ phiên bản cũ; không tự chọn “mới hơn thì ghi đè”.
- Move chỉ được xây dựng sau backup, recovery và restore.
- Move của MVP là chuyển vào quarantine cùng volume nguồn sau xác minh mới;
  chưa có xóa vĩnh viễn và chưa giải phóng dung lượng nguồn.
- Không biến trạng thái Planned, cache hash hoặc xác minh cũ thành quyền xóa.

Hãy bắt đầu bằng kiểm tra môi trường, sau đó tạo thư mục dự án và hoàn thành
lát cắt đầu tiên trong phạm vi nêu trên.
```

### 18.1. Các lệnh kiểm tra dự kiến trong dự án tương lai

Những lệnh này là hướng dẫn cho lần triển khai sau; chúng chưa được chạy để tạo sản phẩm trong lần xuất tài liệu này.

```powershell
dotnet --list-sdks
dotnet new sln --name SmartBackupMove --format sln
dotnet build .\SmartBackupMove.sln
dotnet test .\SmartBackupMove.sln
dotnet run --project .\src\SmartBackupMove.WinForms\SmartBackupMove.WinForms.csproj
```

Lệnh tạo solution chỉ áp dụng sau khi đứng trong thư mục dự án mới và kiểm tra chưa có solution tương ứng. Các lệnh build/test cần dependencies đã restore được. Lệnh run do người dùng chủ động chạy; không tự mở UI trong bước khởi tạo.

## 19. Checklist tự rà soát trước khi triển khai thực tế

- [ ] Đã hiểu chống trùng áp dụng cho toàn destination root, kể cả khác tên/nhánh.
- [ ] Phân biệt tái sử dụng nội dung với phục hồi cấu trúc nhờ manifest.
- [ ] Cập nhật giữ phiên bản; không mirror và không tự dọn dữ liệu đích.
- [ ] Có staging, xác minh lại đường dẫn cuối và journal trước side effect.
- [ ] Có đối soát khi filesystem và catalog lệch nhau sau crash.
- [ ] Move bị khóa nếu không đủ chứng cứ mới hoặc chưa kiểm thử native.
- [ ] Vùng quarantine có thể hoàn tác, không tự hết hạn; UI nói rõ chưa giải phóng dung lượng.
- [ ] File đặc biệt không được coi là bảo toàn đầy đủ chỉ vì hash luồng chính đúng.
- [ ] Có kiểm thử vòng backup/restore cho nhiều đường dẫn chung một nội dung.
- [ ] Báo cáo tách rõ “đã chạy đạt”, “thất bại” và “chưa chạy”.

## 20. Tài liệu kỹ thuật tham chiếu

Các nguồn dưới đây làm căn cứ cho lựa chọn nền tảng và API. Các chính sách nghiệp vụ, trạng thái journal và điều kiện Move trong tài liệu này là thiết kế đề xuất, không phải bảo đảm tự có của những API đó.

- [Chính sách hỗ trợ .NET — Microsoft](https://dotnet.microsoft.com/en-us/platform/support/policy).
- [FileShare — kiểm soát chia sẻ đọc, ghi và xóa](https://learn.microsoft.com/en-us/dotnet/api/system.io.fileshare?view=net-10.0).
- [FileStream.Flush — ghi và flush các buffer](https://learn.microsoft.com/en-us/dotnet/api/system.io.filestream.flush?view=net-10.0).
- [File.Replace — thay file và tạo bản sao dự phòng](https://learn.microsoft.com/en-us/dotnet/api/system.io.file.replace?view=net-10.0).
- [SetFileInformationByHandle — thay đổi thông tin qua handle Windows](https://learn.microsoft.com/en-us/windows/win32/api/fileapi/nf-fileapi-setfileinformationbyhandle).
- [WinForms — cập nhật control an toàn giữa các luồng](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/controls/how-to-make-thread-safe-calls).

**Trạng thái bàn giao tài liệu:** Đã mô tả thiết kế, các giai đoạn, tiêu chí nghiệm thu và prompt khởi tạo. Chưa tạo hay kiểm thử ứng dụng Smart Backup & Move; không có thao tác trên cây dữ liệu nguồn/đích thực tế.

