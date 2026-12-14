# Checklist kiểm thử thủ công P10

**Chưa chạy UI trong phiên Codex.** Người dùng tự chạy, chỉ thao tác fixture tự tạo riêng có marker; không dùng dữ liệu thật. Ghi ngày, Windows/.NET, volume/filesystem, kết quả và ảnh/lỗi vào cột thực tế. Không coi test tự động là bằng chứng đã bấm UI.

Chuẩn bị nguồn và đích riêng; file mới, hai tên cùng nội dung, cùng tên khác nội dung, tiếng Việt, file rỗng, vài file đủ lớn để bấm Hủy. Chuẩn bị root restore trống. Move cần hai volume NTFS khác nhau và quarantine ngoài cả hai cây, cùng volume nguồn. Giữ bản gốc fixture ngoài phạm vi thử khi cần lặp lại.

| Bước người dùng thực hiện | Kết quả mong đợi | Thực tế |
|---|---|---|
| Mở ứng dụng; chưa chọn root | Bảng trống, không tự quét/tạo kho; Sao lưu/Dọn nguồn/Hủy khóa | Chưa chạy |
| Chọn nguồn/đích, quét xem trước | UI vẫn phản hồi; tiến độ cập nhật có giới hạn; không đổi bytes/cấu trúc hai cây | Chưa chạy |
| Xem dữ liệu trùng, xung đột và ứng viên chưa đối chiếu | Lý do tiếng Việt; phân biệt bản xác minh với “Có thể trùng (chưa đối chiếu bytes)”; không có nút xóa trùng | Chưa chạy |
| Đổi bộ lọc/root/chế độ sau quét | Plan mờ/hết hiệu lực, Sao lưu và xuất báo cáo khóa; quét lại để dùng | Chưa chạy |
| Quét có file khóa/lỗi ACL hoặc cloud fixture được chuẩn bị riêng | Lỗi rõ đường dẫn, scan thiếu khóa Sao lưu; cloud ghi CHƯA ĐƯỢC SAO LƯU, không hydrate | Chưa chạy |
| Lưu JSON/CSV bên ngoài hai cây; thử tên file đã có | UTF-8 giữ tiếng Việt; CSV không chạy công thức; file có sẵn nguyên; không xuất vào hai cây | Chưa chạy |
| Bấm Sao lưu, chọn Không trong xác nhận | Không tạo/mở kho, không chép; có thể xác nhận lại | Chưa chạy |
| Bấm Sao lưu, chọn Có | Thấy số file/byte, tiến độ; nguồn nguyên; kết quả từng file và job hoàn tất chỉ sau manifest bền vững | Chưa chạy |
| Quét lại và Sao lưu dữ liệu không đổi | Không thêm nội dung mới; mapping đủ đường nguồn | Chưa chạy |
| Hủy giữa scan/copy/xác minh | UI nhận yêu cầu; dừng tại điểm an toàn, không thành công giả, không tự Move; dữ liệu dở giữ để đối soát | Chưa chạy |
| Đóng cửa sổ lúc scan/backup/restore đang bận | Không treo; yêu cầu hủy, chờ task dừng rồi đóng; lần mở sau Inspect chỉ quan sát | Chưa chạy |
| Mở kho fixture có job dở đã tạo có chủ đích | Hiện Công việc chưa hoàn tất; Sao lưu/Move khóa; không tự sửa/rename/xóa | Chưa chạy |
| Chọn từng hành động recovery và xác nhận | Chỉ operation được chọn thay đổi; chỉ staging có ownership mới được bỏ; đối soát lại rồi mới mở Sao lưu | Chưa chạy |
| Khôi phục manifest đầy đủ vào root trống | Preview số file/byte, xác nhận, đủ tên/bytes kể cả nội dung dùng chung/Unicode/rỗng; kho nguyên | Chưa chạy |
| Khôi phục manifest phần | Cảnh báo job chưa đầy đủ, chỉ phần có mapping; danh sách thiếu hoặc chưa xác định rõ ràng | Chưa chạy |
| Khôi phục vào root có dữ liệu; file đích kho bị thiếu/sai hash | Không ghi đè; không thay bằng file cùng tên; báo lỗi rõ | Chưa chạy |
| Hủy restore và xem/dọn staging theo lựa chọn | Chỉ staging thuộc operation được chọn bị dọn; final và nguồn/kho nguyên; lần thử sau dùng root trống | Chưa chạy |
| Sau Backup đầy đủ, chọn Move; bấm Dọn nguồn đã xác minh | Hiện danh sách cụ thể; xác nhận volume/file/byte/quarantine; chưa có rename trước xác nhận | Chưa chạy |
| Move fixture giữa hai volume NTFS và quarantine cùng volume nguồn | Xác minh mới từng file, rename qua handle; file vào quarantine giữ identity/bytes; báo dung lượng CHƯA được giải phóng | Chưa chạy |
| Thử cùng volume, nguồn đổi, đích mất/đổi hoặc recovery chờ | Move từ chối, nguồn giữ nguyên, lỗi rõ | Chưa chạy |
| Đổi root/bộ lọc rồi đổi về sau Backup | Không tự khôi phục quyền Dọn nguồn cũ; phải lập/chạy job phù hợp lại | Chưa chạy |
| Đối soát kho rồi hoàn tác quarantine | File về đúng tên/bytes, journal ghi kết quả; không tự xóa quarantine | Chưa chạy |
| Trước hoàn tác tạo file khác chiếm tên gốc | Không ghi đè file winner; chọn tên khác trong root nguồn, bytes hai file nguyên | Chưa chạy |

Không tự rút ổ hoặc cắt điện khi đang làm dữ liệu. Các diễn tập rút ổ vật lý/mất điện, EFS thật, cloud provider thật và mount point chỉ được ghi đạt sau khi người dùng bố trí môi trường riêng và chạy thực tế. Lưu các giới hạn chưa thử trong báo cáo, không chuyển thành “đạt” từ test mô phỏng.
