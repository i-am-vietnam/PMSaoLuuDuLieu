# Hướng dẫn cho agent

Đọc docs\SAFETY_RULES_VI.md trước khi sửa mã.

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

