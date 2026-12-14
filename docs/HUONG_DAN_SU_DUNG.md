# Hướng dẫn sử dụng Smart Backup & Move

Ứng dụng dành cho Windows 11 x64. Bản đóng gói framework-dependent cần người dùng cài **.NET Desktop Runtime 10 x64**; SDK chỉ cần khi build từ mã nguồn. Không tự cài runtime hoặc tự chạy publish. Xem lệnh build/publish trong README.

## Xem trước chỉ đọc

1. Bấm **Chọn** cho Nguồn và Đích; hai cây phải riêng biệt, không trùng/lồng nhau hoặc alias qua junction. Không tự quét khi mở ứng dụng.
2. Giữ chế độ **Sao lưu** mặc định. Bộ lọc rỗng chọn mọi file; ví dụ `*.pdf;*.docx` hoặc `Đã học/**`.
3. Bấm **Quét và xem trước**. Bảng hiển thị bản đích thực tế, hành động, lý do, chứng cứ xác minh và tình trạng dọn nguồn. Xem trước không tạo `.smartbackup` hoặc sửa cây dữ liệu.
4. Kiểm tra lỗi, mục loại trừ và cảnh báo cloud. Placeholder cloud/offline **CHƯA ĐƯỢC SAO LƯU**, không tự tải về. Scan thiếu hoặc xung đột khóa Sao lưu.
5. Đổi nguồn/đích/bộ lọc/chế độ làm plan hết hiệu lực; cần quét lại để Sao lưu. Lọc hiển thị hành động chỉ thay các hàng nhìn thấy.

Bản trùng đã đối chiếu bytes khác với **Có thể trùng (chưa đối chiếu bytes)**: nhóm thứ hai chỉ là ứng viên hash còn lại sau bản phù hợp đầu tiên, không phải chứng cứ cho dọn nguồn. Không tự xóa các bản trùng đích. Thanh tiến độ ghi số byte thực đọc, tách khỏi byte nội dung cần chép.

**Lưu báo cáo** tạo file JSON UTF-8 hoặc CSV UTF-8 có BOM bên ngoài hai cây; không ghi đè file có sẵn. CSV escape dấu nháy/phẩy/xuống dòng và vô hiệu công thức. Báo cáo xem trước không phải manifest phục hồi.

## Sao lưu

Bấm **Sao lưu** khi plan đầy đủ và còn hiệu lực, xem nguồn/đích, số file mới và tổng byte rồi xác nhận. Chọn Không không mở/tạo kho. Chọn Có mới bắt đầu staging → flush → xác minh → commit mapping. File có sẵn chỉ được dùng lại sau đối chiếu mới; khác nội dung giữ phiên bản riêng, không ghi đè. Nguồn được giữ nguyên.

File có mapping đã commit chưa đồng nghĩa job hoàn tất. Chỉ kết quả job đầy đủ và manifest bền vững mới đủ điều kiện mở bước xét Move. Lỗi manifest giữ mapping nhưng báo job chưa hoàn tất. Kế hoạch đã dùng không thể chạy Sao lưu lần nữa; quét lại trước lần chạy tiếp. Sao lưu cùng volume được phép nhưng không bảo vệ khi volume đó hỏng.

Bấm **Hủy** để yêu cầu dừng ở điểm an toàn; thao tác flush/commit đang diễn ra có thể cần hoàn tất trước khi trả về. Đóng cửa sổ lúc bận cũng yêu cầu hủy và đợi bất đồng bộ rồi mới đóng. Hủy không tự rollback mapping đã commit, không tự xóa staging/final cần đối soát và không tự Move.

## Manifest và khôi phục

Manifest đầy đủ nằm tại `<đích>\.smartbackup\manifests\<JobId>.json`. Manifest phần do recovery công bố có PublicationId riêng, không ghi đè manifest cũ. Giữ nguyên catalog/journal/marker và các bản nội dung trong kho; không sửa tay đường dẫn hoặc JSON để ép thành công.

Bấm **Khôi phục**, chọn manifest và thư mục nhận trống riêng, hoặc thư mục mới có cha đã tồn tại. Có thể chọn một file/cây con. Bấm **Xem trước khôi phục**, xem số file/byte, mục thiếu và xung đột; sau đó xác nhận **Khôi phục**. Root nhận không được trùng/lồng nguồn cũ hoặc kho, hoặc đi qua reparse. Mỗi đường nguồn trong manifest có một file nhận riêng dù nội dung dùng chung. Bản nội dung thiếu/sai hash làm file đó lỗi; không tự thay bằng file cùng tên.

Manifest phần chỉ khôi phục phần đã commit và báo rõ job chưa đầy đủ cùng đường thiếu; bản cũ không xác định được danh sách thì báo chưa xác định. Hủy/lỗi có thể giữ staging sở hữu trong root nhận; bấm **Dọn staging đã chọn…**, đánh dấu đường dẫn trong **Chọn staging dở cần xóa**, rồi xác nhận **Xóa các staging đã đánh dấu**, hoặc dùng một thư mục trống khác cho lần thử tiếp. Quyền dọn chỉ có trong màn hình/phiên vừa chạy; đóng màn hình làm mất chứng cứ trong bộ nhớ và file còn lại phải được kiểm tra riêng. Dọn staging không xóa file đã commit hoặc dữ liệu nguồn.

## Move vào quarantine và hoàn tác

`MoveFeatureVerified=true` đã được bật sau kiểm thử native hai volume trong P9. Đây vẫn là bước riêng sau Sao lưu; mặc định không dọn nguồn.

1. Hoàn thành một job Sao lưu đầy đủ với manifest bền vững và không còn recovery chờ.
2. Giữ nguyên nguồn, đích và bộ lọc của job, chọn **Move qua vùng cách ly**. Đổi mode chỉ mở bước xét; không tự chuyển file. Đổi root/bộ lọc loại bỏ điều kiện dọn của job trên màn hình.
3. Bấm **Dọn nguồn đã xác minh**, chọn từng file và nhập quarantine ngoài cả hai cây, có thư mục cha tồn tại, cùng volume NTFS nguồn. Nguồn và đích phải là hai volume NTFS khác nhau.
4. Đọc xác nhận nguồn/đích/volume, danh sách, số file, byte logic và vị trí quarantine rồi duyệt. Mỗi file phải được xác minh bytes mới qua handle ổn định và journal bền vững trước rename; thiếu chứng cứ thì giữ nguồn và báo lỗi.

**Dung lượng ổ nguồn CHƯA được giải phóng.** Move chỉ đổi vị trí file vào quarantine cùng volume, không có xóa vĩnh viễn hoặc tự dọn theo thời gian. Không tự xóa thư mục nguồn rỗng.

Để hoàn tác, bấm **Kiểm tra/đối soát kho**, chọn mục quarantine và hành động hoàn tác. Ứng dụng kiểm identity/journal rồi rename ngược không ghi đè. Tên gốc bị chiếm: giữ file đang có, chọn đường khác trong root nguồn khi được yêu cầu. Không tự di chuyển quarantine bằng Explorer nếu còn cần đối soát bằng journal.

## Sau gián đoạn hoặc lỗi

Chọn đúng kho rồi bấm **Kiểm tra/đối soát kho**. Inspect chỉ quan sát, không tự tiếp tục copy/rename/dọn nguồn. Khi còn mục chưa đối soát, Sao lưu mới và Move bị khóa. Chọn từng hành động phù hợp sau khi xem chứng cứ: nhận file cuối, xác minh staging rồi tiếp tục, bỏ đúng staging của operation, hoặc giữ file và đánh dấu mồ côi. Nếu còn WAL, chọn đối soát/checkpoint; không tự xóa WAL/SHM.

Job lỗi/hủy có thể xuất **manifest cho phần đã commit** sau khi từng operation được đối soát và bản đích được xác minh mới. Manifest phần không cấp quyền Move. Sai volume, metadata/marker lạ, WAL hỏng hoặc không đủ chứng cứ: dừng và giữ dữ liệu; không đổi chữ ổ rồi tiếp tục vào ổ khác.

## Phạm vi hỗ trợ và giới hạn

Move được kiểm thử trên NTFS hai volume; hard link, ADS, EFS, placeholder/cloud, reparse, scan thiếu, cùng identity hoặc cùng volume đều bị chặn. Sao lưu kiểm giới hạn dung lượng/filesystem trước chép; FAT32 có giới hạn kích thước file và không thuộc phạm vi Move. Nên dùng NTFS cục bộ đúng phạm vi đã kiểm thử; không suy ra bảo đảm cho mọi NAS/removable/filesystem.

Khôi phục hỗ trợ LastWriteUtc và Archive/Hidden/ReadOnly/NotContentIndexed khi môi trường cho phép; ACL, ADS, EFS, cấu trúc hard link, thời gian tạo/truy cập và thư mục rỗng ngoài manifest chưa được bảo toàn. Metadata lỗi có cảnh báo riêng. EFS thật, cloud provider thật, mount point, rút ổ vật lý, mất điện phần cứng và thao tác UI trực quan còn cần kiểm tra riêng; xem `KIEM_THU_THU_CONG_VI.md`. Test fault injection không thay diễn tập phần cứng. Xác minh hiện tại không bảo đảm thiết bị sẽ không hỏng hoặc dữ liệu không bị sửa về sau.

