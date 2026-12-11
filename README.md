# HAU KTX — Hệ thống đăng ký và quản lý ký túc xá

Đồ án môn Phát triển phần mềm hướng dịch vụ. Hệ thống minh họa quy trình **sinh viên nộp hồ sơ → ADMIN duyệt → sinh viên chọn phòng → sinh viên xác nhận chỗ ở**. Hồ sơ chưa được duyệt không thể giữ phòng.

[Bản thiết kế Figma đã chỉnh](https://www.figma.com/design/UmWIBc87RxsmFXrUotYXkH) kết hợp bố cục, màu xanh và nền kem của bản Figma gốc với các màn hình nghiệp vụ chạy bằng API thực tế. Giao diện có ảnh tòa nhà, ảnh riêng cho từng phòng, bộ lọc tầng, thông tin đơn và chuyển động có hỗ trợ chế độ giảm chuyển động.

## Thành phần

| Dịch vụ | Cổng | Phạm vi |
|---|---:|---|
| Student Service | 5001 | Đăng nhập, hồ sơ sinh viên, kiểm tra điều kiện đăng ký |
| Dormitory Service | 5002 | Tòa nhà, phòng, sức chứa, giữ/chốt/giải phóng chỗ |
| Registration Service | 5003 | Hồ sơ đăng ký, duyệt/từ chối/hủy, điều phối quy trình, lịch sử và chống gửi lặp |
| Web UI | 3000 | Giao diện sinh viên và quản trị viên |

Ba dịch vụ nghiệp vụ chạy thành tiến trình riêng và giao tiếp qua REST/HTTP. Registration kiểm tra Student khi tiếp nhận hồ sơ và khi chọn phòng. Quy trình chọn phòng phối hợp cả ba dịch vụ: Registration → Student để kiểm tra điều kiện → Dormitory để giữ chỗ. Dormitory còn được dùng khi xác nhận và giải phóng chỗ hết hạn.

## Hướng dẫn cài đặt và chạy

**MySQL 8 hoặc MariaDB là bắt buộc.** Ứng dụng không có chế độ lưu JSON khi chạy. Cần cài .NET SDK 8, Node.js 18 trở lên, PowerShell 7 và một máy chủ MySQL/MariaDB đang chạy. Trên Windows có thể dùng XAMPP; nhấn Start tại MySQL rồi mở `http://localhost/phpmyadmin`.

1. Sao chép `database/mysql-init.sql` vào phpMyAdmin, đổi `CHANGE_THIS_PASSWORD` thành mật khẩu tự chọn trong câu lệnh `CREATE USER`, rồi chạy script. Script tạo ba database theo phạm vi dịch vụ và tài khoản runtime chỉ có quyền thao tác trên các database này. Có thể bỏ qua SQL khởi tạo nếu đã có sẵn ba database và user tương đương; trong trường hợp đó, user cần quyền đọc/ghi và tạo bảng trong từng database.
2. Tạo cấu hình cục bộ từ thư mục gốc dự án:

```powershell
Copy-Item .env.example .env
notepad .env
```

Đặt `DORM_MYSQL_CONNECTION` đúng mật khẩu đã chọn. Ví dụ với user trong script trên:

```text
DORM_MYSQL_CONNECTION=Server=localhost;Port=3306;User ID=dormitory_app;Password=MAT_KHAU_CUA_BAN;SslMode=Preferred
```

3. Trong cùng thư mục dự án, chạy:

```powershell
Set-ExecutionPolicy -Scope Process Bypass
./scripts/start.ps1
```

Script đọc `.env`, kiểm tra MySQL có cấu hình, build ba dịch vụ rồi khởi động chúng và Web UI. Nếu thiếu cấu hình hoặc MySQL không kết nối được, dịch vụ không chuyển sang lưu tệp; lệnh khởi động báo lỗi và log nằm trong `.local`. Khi ba health check sẵn sàng, mở `http://localhost:3000`.

Lần đầu, từng dịch vụ tạo bảng nếu thiếu rồi nạp seed vào collection trống: 200 sinh viên và ba tài khoản trong `student_db`; ba tòa, 54 phòng và 12 lượt ở ban đầu trong `dormitory_db`; 12 hồ sơ đã cấp phòng cùng 48 mốc lịch sử trong `registration_db`. Các database phải được tạo trước bằng SQL hoặc tài khoản database administrator. Dữ liệu seed chỉ bổ sung khi collection tương ứng trống hoặc thiếu danh mục; các giao dịch đã có không tự bị ghi đè. Seed JSON trong `data/seed/` là dữ liệu đóng gói để nạp ban đầu, không phải chế độ lưu khi chạy. Ứng dụng không tự chuyển các giao dịch cũ từ thư mục `services/data` sang MySQL.

Kiểm tra các dịch vụ trong PowerShell:

```powershell
Invoke-RestMethod http://localhost:5001/health
Invoke-RestMethod http://localhost:5002/health
Invoke-RestMethod http://localhost:5003/health
```

Ba phản hồi phải có `status: UP`. Tài khoản thử: `student01` / `student123`, `student02` / `student123`, và quản trị viên `admin01` / `admin123`. Sinh viên nộp hồ sơ trước; ADMIN duyệt; sinh viên mới chọn và xác nhận phòng. Dừng các tiến trình do script khởi động:

```powershell
./scripts/stop.ps1
```

Các collection MySQL lần lượt là `Students`, `UserAccounts`; `Buildings`, `Rooms`, `Reservations`; và `Registrations`, `RegistrationHistory`, `IdempotencyKeys`, `SagaJournal`. Mỗi bảng lưu `RecordKey` làm khóa chính và `DataJson` kiểu JSON. Chạy `database/verify.sql` trong phpMyAdmin để xem database và đếm bản ghi. Sơ đồ ER trong báo cáo diễn tả thực thể/quy tắc nghiệp vụ; schema cài đặt hiện là các collection JSON trong bảng MySQL, chưa chuẩn hóa thành từng cột quan hệ.

Để chạy kiểm thử backend, dùng một máy chủ MySQL/MariaDB riêng và chuỗi kết nối có quyền tạo/xóa database. Script tạo ba database tạm có tiền tố ngẫu nhiên, chạy toàn bộ API với dữ liệu seed trong MySQL, rồi tự xóa đúng ba database tạm đó:

```powershell
./tests/backend/catalog-integrity.ps1
./tests/backend/profile-first-flow.ps1 -MySqlConnection 'Server=localhost;Port=3306;User ID=root;Password=MAT_KHAU;SslMode=Preferred'
```

Không dùng lệnh kiểm thử đó với máy chủ chứa dữ liệu cần giữ. Secret JWT/giao tiếp liên dịch vụ được giữ riêng trong `.local`; không đưa `.env`, `.local` hoặc dữ liệu vận hành vào gói nộp.

## Tài khoản dữ liệu mẫu

Bộ dữ liệu mô phỏng gồm **200 sinh viên**, **3 tòa A/B/C**, mỗi tòa **18 phòng** trên **3 tầng**, mỗi tầng **6 phòng** (tổng **54 phòng**). Ảnh chính của mỗi phòng là một ảnh minh họa riêng, đã kiểm tra số bề mặt ngủ nhìn thấy đúng với sức chứa 2, 4 hoặc 6. Gallery có thêm ảnh tham khảo cho hành lang, góc học tập và mặt ngoài phòng; các ảnh này không được diễn giải là ảnh khảo sát hiện trạng HAU. Hai tài khoản sinh viên bên dưới phục vụ trình diễn; các hồ sơ còn lại không tự động có tài khoản đăng nhập. Quản trị viên có thể cấp tài khoản khi cần.

Khởi động bổ sung hồ sơ/tòa/phòng seed còn thiếu và nạp dữ liệu lưu trú ban đầu khi các collection MySQL tương ứng đang trống. Dữ liệu hồ sơ, lịch sử, giữ chỗ, thông tin đã chỉnh và bộ đếm phòng hiện có được bảo toàn.

Dữ liệu seed gồm 12 sinh viên mô phỏng đã xác nhận lưu trú: A206 có 2/2 chỗ, B204 có 4/4, C202 có 6/6. Mỗi hồ sơ liên kết đúng reservation và bốn mốc lịch sử; nhờ đó có thể xem ngay trạng thái phòng hết chỗ. `student01` và `student02` chưa có đơn để chạy quy trình mới. Đây là dữ liệu khởi tạo, không phải kết quả kiểm thử.

| Vai trò | Tài khoản | Mật khẩu |
|---|---|---|
| Sinh viên | `student01` | `student123` |
| Sinh viên thứ hai (dùng thử cạnh tranh chỗ) | `student02` | `student123` |
| Quản trị viên | `admin01` | `admin123` |

Hệ thống chỉ có hai vai trò `ADMIN` và `STUDENT`. Cơ sở dữ liệu cũ có tài khoản vai trò đã bỏ sẽ được chuyển sang `ADMIN` khi khởi động, giữ nguyên mật khẩu và trạng thái; cần đăng nhập lại.

Tài khoản chỉ phục vụ chạy thử tại máy cá nhân. Hãy thay mật khẩu và secret trước khi đưa lên môi trường dùng thật.

## Kiểm thử và tái hiện quy trình

- Giao diện: đăng nhập với tài khoản sinh viên, nộp hồ sơ không chọn phòng; đăng nhập `admin01` để duyệt; quay lại sinh viên để chọn phòng trống và xác nhận.
- Đăng ký KTX gồm ba bước: thông tin cá nhân và người liên hệ; học tập và nhu cầu lưu trú; kiểm tra và cam đoan trước khi gửi. Nội dung khai báo được lưu cùng hồ sơ để admin xét duyệt. Hồ sơ của tôi có lịch sử xử lý thực tế.
- Hồ sơ cá nhân: sinh viên cập nhật email, điện thoại và địa chỉ liên hệ. Quản trị viên có thêm màn hình cấp/sửa tài khoản và kiểm tra kết nối ba dịch vụ.
- API: mở `docs/api/HAU-KTX.postman_collection.json` trong Postman, chạy các request theo thứ tự từ đăng nhập đến xác nhận. Collection đặt sẵn biến token, mã hồ sơ, khóa chống lặp và mã phòng.
- Hợp đồng đầy đủ: `docs/api/README.md` mô tả endpoint, DTO, quyền, mã lỗi và quy tắc gửi lại yêu cầu.
- Kiểm thử tự động cô lập: `./tests/backend/profile-first-flow.ps1`. Bộ kiểm thử build và chạy dịch vụ trên các cổng riêng với thư mục dữ liệu tạm; không sửa dữ liệu mẫu của ứng dụng đang chạy.

Kết quả kiểm thử với cấu hình MySQL hiện tại: **115/115** yêu cầu API đạt trên MariaDB 10.4.32; bộ seed/danh mục đạt **98/98** kiểm tra. Các kiểm tra giao diện đã lưu gồm biểu mẫu ba bước **20/20**, gallery/ảnh phòng **20/20**, làm mới lịch sử xét duyệt **8/8**, và tài khoản/phân quyền **9/9**. Các ca API gồm tranh slot cuối, chống lặp, xử lý bù, phản hồi chậm sau khi dữ liệu đã ghi, hết hạn, phân quyền và lưu bền sau khi khởi động lại cả ba dịch vụ.

Giao diện còn có bộ kiểm thử bổ sung **9/9** tình huống về cập nhật liên hệ, cấp/sửa tài khoản, đăng nhập và phân quyền quản trị. Các kết quả được ghi từ các dịch vụ chạy thật với dữ liệu kiểm thử cô lập. Báo cáo Word cuối cùng nhúng các ảnh giao diện và ảnh kiểm thử cần thiết để đọc ngoại tuyến.

Các kiểm thử API tạo dữ liệu trong database thử nghiệm có tiền tố ngẫu nhiên, sau đó xóa chúng. Cờ lỗi mô phỏng chỉ được bật trong tiến trình kiểm thử, không bật khi chạy ứng dụng.

Trước mỗi lần chạy quy trình thủ công, dùng tài khoản chưa có hồ sơ hiệu lực hoặc tạo một bản sao dự án sạch. Bộ test tự động dùng dữ liệu riêng để chạy lặp lại được.

## Cấu trúc bàn giao

- `services/`: mã nguồn ba dịch vụ và thư viện dùng chung; không bao gồm dữ liệu người dùng cục bộ.
- `web/`: giao diện tĩnh và máy chủ tệp Node.js.
- `tests/backend/`: kiểm thử API tự động.
- `docs/api/`: bộ request Postman.
- `docs/report-final.docx`: bản Word cuối đã kiểm tra, gồm ba chương, ảnh giao diện, ảnh kiểm thử và sơ đồ.
- `docs/evidence/`: kết quả kiểm thử JSON và hai màn hình kết quả kiểm thử; ảnh giao diện, sơ đồ nguồn và ảnh tham khảo đã được nhúng vào báo cáo Word.
- `data/seed/`: dữ liệu mẫu sạch, được sao chép khi khởi động lần đầu.
- `database/`: SQL khởi tạo tài khoản/database và câu truy vấn kiểm tra MySQL.
- `scripts/`: khởi động, dừng và tạo gói nộp.

Tạo gói nộp bằng `./scripts/package.ps1`. Báo cáo Word nằm tại `docs/report-final.docx`; gói chỉ chứa một báo cáo và không kèm PDF, cache, log, secret, tệp build, ảnh tham khảo hay ảnh giao diện rời. Phân công và tự đánh giá đã được nhóm xác nhận trong `docs/CONTRIBUTIONS.md`: Huyền phụ trách Student, Trang phụ trách Dormitory, Nhung phụ trách Registration, giao diện và báo cáo; cả ba cùng tích hợp và kiểm thử. Vai trò tài khoản chỉ gồm `ADMIN` và `STUDENT`.

