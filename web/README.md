# Giao diện HAU KTX

Giao diện dùng HTML/CSS/JavaScript thuần và Node.js 18 trở lên, không cần cài gói npm ngoài.

Chạy toàn hệ thống từ thư mục gốc bằng `./scripts/start.ps1`; cách này cấu hình URL và secret chung cho ba dịch vụ. Trang web ở `http://localhost:3000`, Student Service ở cổng 5001, Dormitory Service ở cổng 5002, Registration Service ở cổng 5003.

Luồng giao diện: sinh viên nộp hồ sơ chưa chọn phòng; cán bộ duyệt hoặc từ chối; chỉ hồ sơ `APPROVED` mới được chọn phòng; sinh viên xác nhận phòng đã giữ. Giao diện sử dụng dữ liệu API thật và báo lỗi khi dịch vụ không sẵn sàng.
