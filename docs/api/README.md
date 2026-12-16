# Hợp đồng API HAU KTX

MySQL 8 hoặc MariaDB là yêu cầu bắt buộc khi chạy dịch vụ; kho JSON runtime không được hỗ trợ. Trước khi chạy `scripts/start.ps1`, tạo các database `student_db`, `dormitory_db`, `registration_db` bằng `database/mysql-init.sql` và cấu hình `DORM_MYSQL_CONNECTION` trong `.env`. Dịch vụ tạo bảng còn thiếu và nạp seed vào collection trống. Xem README gốc để biết cấu hình XAMPP, tài khoản mẫu và lệnh kiểm tra dữ liệu.

Ba địa chỉ mặc định: Student `http://localhost:5001`, Dormitory `http://localhost:5002`, Registration `http://localhost:5003`. Body/response dùng JSON với tên trường camelCase. Gửi `Content-Type: application/json` cho thao tác có body. ID là chuỗi định danh; không suy ra ID từ vị trí trong danh sách.

Đăng nhập trả `token` và `user`; API được bảo vệ nhận `Authorization: Bearer <token>`. Quyền “chủ hồ sơ” là sinh viên có `studentId` trùng hồ sơ; hệ thống chỉ có hai vai trò `STUDENT` và `ADMIN`; quản trị viên thực hiện xét duyệt, quản lý tòa/phòng và tài khoản. Tài khoản mẫu và cách chạy xem README ở gốc dự án. `GET /health` có ở cả ba dịch vụ, trả `service`, `status: "UP"` và cổng mặc định.

## Student Service

| HTTP và đường dẫn | Quyền | Body / kết quả |
|---|---|---|
| POST `/api/auth/login` | Công khai | `{username,password}` → 200 `{token,user:{id,studentId,username,role,fullName}}`; 401 sai thông tin |
| GET `/api/auth/me` | Đã đăng nhập | Thông tin principal của token |
| GET `/api/students` | Quản trị viên | Danh sách sinh viên |
| GET `/api/students/{id}` | Chính sinh viên / quản trị viên | Hồ sơ Student; 404 nếu không có |
| GET `/api/students/{id}/eligibility` | Chính sinh viên / quản trị viên | `{eligible,reason,student}`; dùng khi nộp hồ sơ và khi chọn phòng |
| POST `/api/students` | ADMIN | StudentWrite → 201 Student; 409 mã sinh viên trùng |
| PUT `/api/students/{id}` | Chính sinh viên / quản trị viên | StudentWrite → 200 Student; cập nhật toàn bộ các trường trong DTO |
| PATCH `/api/students/{id}/status` | ADMIN | `{status}` với ACTIVE, INACTIVE hoặc SUSPENDED |
| GET `/api/accounts` | ADMIN | Danh sách tài khoản, luôn loại PasswordHash |
| POST `/api/accounts` | ADMIN | AccountWrite → 201 tài khoản không có mật khẩu/hash |
| PUT `/api/accounts/{id}` | ADMIN | AccountWrite → 200; password null/rỗng giữ mật khẩu hiện tại |

StudentWrite gồm `studentCode`, `fullName`, `email` bắt buộc; các trường tùy chọn `dateOfBirth`, `gender`, `phone`, `className`, `faculty`, `address`. Mã sinh viên phải duy nhất. Student bổ sung `studentId`, `status`, `createdAt`, `updatedAt` do dịch vụ quản lý.

AccountWrite gồm `username`, `password`, `role`, `studentId`, `isActive`. Role nhận STUDENT/ADMIN; tài khoản STUDENT phải liên kết Student đang tồn tại. Mật khẩu mới ít nhất 8 ký tự, tên đăng nhập duy nhất không phân biệt hoa thường. Mật khẩu được băm PBKDF2; API không trả hash. Dữ liệu cũ có vai trò MANAGER được chuyển sang ADMIN khi khởi động, giữ nguyên ID, tên đăng nhập, mật khẩu và trạng thái hoạt động. Token mang vai trò cũ phải đăng nhập lại; API không chấp nhận tạo hoặc cập nhật tài khoản với vai trò khác STUDENT/ADMIN.

## Dormitory Service

| HTTP và đường dẫn | Quyền | Body / kết quả |
|---|---|---|
| GET `/api/buildings` | Công khai | Danh sách tòa nhà |
| POST `/api/buildings` | Quản trị viên | `{buildingId,buildingName,address,status,gender}` → 201; `gender` là `Nam`, `Nữ` hoặc `Tất cả`; 409 mã trùng |
| GET `/api/rooms` | Công khai | Danh sách phòng và các bộ đếm chỗ |
| GET `/api/rooms/available` | Công khai | Chỉ phòng ACTIVE còn chỗ |
| GET `/api/rooms/{id}` | Công khai | Phòng theo ID/mã; 404 nếu không có |
| POST `/api/rooms` | Quản trị viên | RoomWrite → 201 Room |
| PUT `/api/rooms/{id}` | Quản trị viên | RoomWrite → 200 Room; 409 nếu sức chứa nhỏ hơn số chỗ đã giữ/đang dùng hoặc đổi khu không hợp lệ |
| POST `/api/rooms/{id}/reserve` | Nội bộ | HoldRequest gồm `studentId`, `requestId`, `gender` (`Nam`/`Nữ`) → 201 HELD; từ chối giới tính thiếu/sai với 409; gọi lại cùng request trả 200; phòng đầy trả 409 |
| POST `/api/rooms/{id}/confirm` | Nội bộ | HoldRequest → 200 CONFIRMED; chuyển Reserved sang Occupied đúng một lần |
| POST `/api/rooms/{id}/release` | Nội bộ | HoldRequest → 200 RELEASED; giải phóng chỗ theo trạng thái hiện tại |
| GET `/api/reservations` | ADMIN | Toàn bộ Reservation lưu thực tế, sắp xếp `createdAt` mới nhất trước; sinh viên 403, chưa đăng nhập 401 |
| GET `/api/reservations/{requestId}` | Chủ reservation / quản trị viên / nội bộ | Reservation; 404 nếu chưa thấy kết quả |

RoomWrite gồm `roomCode`, `buildingId` hoặc `buildingName` thuộc tòa đã tồn tại, `floorNumber`, `roomType`, `capacity`, `price`, `status`; `gender` chỉ chọn `Nam` hoặc `Nữ` và bắt buộc với tòa `Tất cả`. Tòa chỉ dành cho Nam/Nữ tự quyết định giới tính phòng; gán phòng khác giới tính tòa trả 409. Các trường mô tả tùy chọn gồm `imageUrl`, `description`, `areaSqm`, `amenities` (mảng chuỗi). Bỏ qua các trường mô tả khi PUT sẽ giữ thông tin đã có. Status là ACTIVE/MAINTENANCE/INACTIVE. Room trả thêm `roomId`, `gender`, `reservedSlots`, `occupiedSlots`, `availableSlots = capacity - reservedSlots - occupiedSlots`. Client không được đặt trực tiếp các bộ đếm.

Building trả thêm `imageUrl`, `description`, `floorCount`, `gender` để hiển thị danh sách tòa và tầng. `Nam`/`Nữ` giới hạn toàn bộ tòa; `Tất cả` cho phép cả hai giới nhưng từng phòng phải được gán riêng cho Nam hoặc Nữ. Dữ liệu mẫu: tòa A dành cho Nam, tòa B dành cho Nữ, tòa C dành cho cả hai (phòng được chia theo giới tính); tổng cộng 3 tòa, 54 phòng, 6 phòng mỗi tầng. Đường dẫn ảnh là tài nguyên tĩnh cục bộ của Web UI, không phải URL Figma tạm thời.

HoldRequest gồm `studentId`, `requestId` và tùy chọn `expiresAt`, `registrationId`. Ba API thay đổi reservation yêu cầu `X-Service-Key` khớp secret server; JWT người dùng không thay thế khóa nội bộ. Không đưa khóa này vào trình duyệt hay Collection công khai. Registration là bên gọi các API này sau khi kiểm tra quyền và trạng thái hồ sơ.

## Registration Service

| HTTP và đường dẫn | Quyền | Body / kết quả |
|---|---|---|
| GET `/api/registrations` | Đã đăng nhập | Quản trị viên xem toàn bộ; sinh viên chỉ xem hồ sơ của mình |
| GET `/api/registrations/{id}` | Chủ hồ sơ / quản trị viên | Chi tiết hồ sơ |
| GET `/api/registrations/student/{studentId}` | Chính sinh viên / quản trị viên | Các hồ sơ của sinh viên |
| GET `/api/registrations/{id}/history` | Chủ hồ sơ / quản trị viên | Lịch sử trạng thái và mã truy vết |
| GET `/api/process-logs` | ADMIN | Mảng SagaJournal lưu thực tế, sắp xếp `updatedAt` mới nhất trước; sinh viên 403, chưa đăng nhập 401 |
| POST `/api/registrations` | STUDENT cho chính mình / quản trị viên | `{studentId,startDate,endDate,note,applicationDetails?}` → 201 PENDING, chưa có phòng; bắt buộc Idempotency-Key |
| PUT `/api/registrations/{id}/approve` | Quản trị viên | Body `{reason?}` tùy chọn → 200 APPROVED; chỉ từ PENDING, chưa giữ chỗ |
| PUT `/api/registrations/{id}/reject` | Quản trị viên | Body `{reason}` bắt buộc → 200 REJECTED; chỉ từ PENDING |
| PUT `/api/registrations/{id}/cancel` | Chủ hồ sơ / quản trị viên | 200 CANCELLED; chỉ từ PENDING |
| PUT hoặc POST `/api/registrations/{id}/select-room` | STUDENT là chủ hồ sơ | `{roomId}` → 200 ROOM_HELD; chỉ sau APPROVED, bắt buộc Idempotency-Key; 409 nếu tòa/phòng không dành cho giới tính hồ sơ |
| PUT `/api/registrations/{id}/confirm-room` | Chủ hồ sơ / quản trị viên | 200 ALLOCATED; yêu cầu giữ chỗ còn hiệu lực |
| POST `/api/registrations/reconcile` | Quản trị viên | Đối soát journal và trạng thái reservation, trả các kết quả xử lý |

Ngày nhận ISO 8601, ví dụ `2027-01-01`. `endDate` phải sau `startDate` (không cùng ngày). Mỗi sinh viên chỉ có một hồ sơ hiệu lực trong PENDING/APPROVED/ROOM_HELD/ALLOCATED. Hồ sơ trả `registrationId`, `requestId`, `studentId`, `status`, ngày lưu trú, ghi chú và mã truy vết; chỉ từ ROOM_HELD mới có `roomId`, `reservationRequestId`, `reservedUntil`.

Biểu mẫu giao diện có ba bước: **Thông tin cá nhân → Thông tin học tập và nhu cầu lưu trú → Kiểm tra và xác nhận**. `applicationDetails` là bản thông tin sinh viên xác nhận khi gửi hồ sơ; được lưu cùng Registration, trả lại khi tra cứu và giữ nguyên qua các bước duyệt/giữ/xác nhận. Nó không cập nhật hồ sơ gốc thuộc Student Service. Sinh viên chỉnh hồ sơ gốc bằng API Student riêng.

```json
{
  "studentId": "SV001",
  "startDate": "2027-01-01",
  "endDate": "2027-06-30",
  "note": "Thông tin thêm nếu có",
  "applicationDetails": {
    "email": "student@example.edu.vn",
    "phone": "0901234567",
    "address": "Địa chỉ thường trú",
    "emergencyContactName": "Nguyễn Thị An",
    "emergencyContactPhone": "0912345678",
    "emergencyRelationship": "Mẹ",
    "semester": "Học kỳ 2, năm học 2026–2027",
    "reason": "Gia đình ở xa trường, cần nơi ở ổn định để học tập.",
    "specialNeeds": "Ưu tiên tầng thấp nếu còn phòng phù hợp.",
    "declarationAccepted": true
  }
}
```

Khi có `applicationDetails`, các trường đều bắt buộc trừ `specialNeeds`: email hợp lệ tối đa 254 ký tự; hai số điện thoại có đúng 10 chữ số ASCII, bắt đầu bằng 0 (bỏ khoảng trắng/dấu chấm trước khi lưu); địa chỉ tối đa 500; tên người liên hệ tối đa 120; quan hệ tối đa 80; học kỳ tối đa 120; lý do 20–500; nhu cầu đặc biệt tối đa 300; cam đoan phải là `true`. Nội dung chuỗi được bỏ khoảng trắng đầu/cuối trước khi lưu. Dữ liệu không hợp lệ trả 400 `INVALID_APPLICATION_DETAILS`. Client cũ có thể bỏ qua/null đối tượng để tiếp tục dùng hợp đồng ngày/ghi chú; đây là tương thích API, giao diện mới luôn gửi bản thông tin đầy đủ. Cùng `Idempotency-Key` nhưng thay đổi bất kỳ trường thông tin nào trả 409 `IDEMPOTENCY_CONFLICT`.

Reservation gồm `reservationId`, `requestId`, `roomId`, `studentId`, `status`, `createdAt`, `expiresAt` và tùy chọn `releaseReason`, `correlationId`; Registration liên kết bằng `reservationRequestId` trùng `requestId`. SagaJournal gồm `operationId`, `registrationId`, `action`, `state`, `reservationRequestId`, `roomId`, `studentId`, `correlationId`, `createdAt`, `updatedAt` và thông tin đối soát. Nhật ký này ghi bước điều phối SELECT_ROOM/CONFIRM_ROOM và phục hồi; không giả lập log chi tiết của Student/Dormitory. Lịch sử xét duyệt vẫn lấy từ `/api/registrations/{id}/history`, có `oldStatus`, `newStatus`, `changedBy`, `changedAt`, `reason`, `correlationId`.

Ghi chú duyệt và lý do từ chối được lưu nguyên nội dung sau khi bỏ khoảng trắng đầu/cuối trong `history.reason`, cùng tên đăng nhập người xử lý và thời điểm thực tế. Ghi chú duyệt không bắt buộc (bỏ qua sẽ lưu `Approved`); nếu nhập cần 5–500 ký tự. Từ chối bắt buộc lý do 5–500 ký tự; thiếu trả 400 `REVIEW_REASON_REQUIRED`, độ dài sai trả 400 `INVALID_REVIEW_REASON`. Gửi lại duyệt khi hồ sơ đã APPROVED trả hồ sơ hiện tại và không ghi thêm lịch sử hoặc thay ghi chú đã lưu.

### Luồng chính và lỗi

1. Đăng nhập sinh viên; POST hồ sơ không có roomId, lưu registrationId.
2. Đăng nhập quản trị viên; approve hồ sơ. Sức chứa phòng chưa thay đổi.
3. Sinh viên gửi select-room. Registration kiểm tra Student, gọi Dormitory giữ một chỗ, lưu ROOM_HELD.
4. Sinh viên confirm-room. Dormitory chuyển giữ chỗ sang đã sử dụng; Registration lưu ALLOCATED.

Gửi `Idempotency-Key`, nên dùng UUID 36 ký tự và giữ nguyên khi gửi lại cùng thao tác. Khóa sau khi ghép tiền tố nghiệp vụ phải không quá 100 ký tự: `create:{key}` hoặc `select:{registrationId}:{key}`. Cùng khóa và cùng body trả kết quả đã lưu; cùng khóa khác body trả 409. Khi giữ chỗ đã hết hạn và hồ sơ được mở lại APPROVED, lần chọn phòng mới dùng khóa mới. `X-Correlation-ID` là mã truy vết tùy chọn, dùng nhất quán trong một luồng.

Response lỗi có `code`, `message` và có thể có `correlationId`. Mã HTTP chính: 400 dữ liệu không hợp lệ; 401 chưa xác thực; 403 sai quyền; 404 không có dữ liệu; 409 xung đột trạng thái/khóa/sức chứa; 500 lỗi lưu; 502 dịch vụ phụ thuộc lỗi; 504 chưa xác định kết quả do timeout. Hãy dùng `code` và trạng thái hiện tại để xử lý, không chỉ nội dung message.

Nếu timeout, tra cứu hồ sơ và reservation theo requestId hoặc gọi reconcile bằng quản trị viên; không mặc định thao tác đã thất bại. Journal được đối soát định kỳ mỗi 5 giây. Khi không lưu được hồ sơ sau reserve, hệ thống giải phóng bù hoặc lưu chờ bù. Sau khi ROOM_HELD và kết quả chống lặp đã được ghi bền, lỗi ghi dấu hoàn tất journal không được giải phóng chỗ đã cam kết; đối soát sẽ hoàn tất dấu này.

## Bộ yêu cầu và kiểm thử

Import `HAU-KTX.postman_collection.json`, dùng dữ liệu mẫu sạch và chạy request 01–09 cho luồng chính. Request 10 là ca hủy riêng, cần điền `pendingRegistrationId` của hồ sơ PENDING mới; không chạy để hủy hồ sơ đã ALLOCATED. Request 11–13 kiểm tra health. Khóa chống lặp được tạo một lần ở Collection Variables; xóa khóa cũ khi bắt đầu một luồng mới trên dữ liệu sạch.

Chạy `./tests/backend/profile-first-flow.ps1` ở gốc dự án để tái hiện tự động các ca phân quyền, đồng thời, gửi lặp, hủy, hết hạn, phản hồi chậm và xử lý bù. Các header tiêm lỗi chỉ có hiệu lực khi bật `DORM_ENABLE_TEST_FAULTS=true` trong tiến trình kiểm thử; ứng dụng mặc định không bật cờ này. Kết quả JSON và ảnh minh chứng nằm trong `docs/evidence`.
