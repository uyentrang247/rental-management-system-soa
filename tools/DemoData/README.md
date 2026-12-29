# Dữ liệu demo Sprint 2

Công cụ chạy thủ công trên máy local, tạo dữ liệu **giả lập**, không gửi email
hoặc chuyển tiền. Không dùng để nạp dữ liệu production.

## Chạy trên máy khác

Yêu cầu SDK theo các project trong repository (.NET 8 cho ứng dụng, .NET 10
nếu chạy bộ test). Tại thư mục gốc repository:

1. Với máy mới, chạy `run_all_services.bat` một lần để khởi tạo database và
   tài khoản nền của từng dịch vụ, sau đó dừng các dịch vụ.
2. Nạp bộ mẫu:

   ```powershell
   dotnet run --project tools/DemoData -- --apply
   ```

3. Chạy lại `run_all_services.bat` và mở http://localhost:5000/Auth/Login.

Chủ trọ: `chutro`, `chutro2`, `chutro3` (mật khẩu hiện có được giữ nguyên).
Khách mới: `demo.khach01` đến `demo.khach42`, mật khẩu demo `123456`.
Các tài khoản số 07, 14, 21, 28, 35, 42 có hợp đồng đã kết thúc và bị vô hiệu
hóa có chủ đích. Dùng 01, 15 hoặc 29 để demo khách có hợp đồng đang hoạt động.

Công cụ thêm 42 hồ sơ/hợp đồng, 6 chi nhánh, 48 phòng và các giao dịch từ
tháng 1 đến tháng hiện tại trong năm chạy công cụ. Số giao dịch phụ thuộc
tháng chạy. Có hóa đơn đã thu, chưa thu, thu một phần; đơn dịch vụ; báo hỏng;
chi nhà cung cấp và tháng nâng cấp nội thất để minh họa lỗ.

## Dữ liệu và sao lưu

- Chạy lại không nhân đôi bộ mẫu; không đặt lại mật khẩu hoặc sửa bản ghi cũ.
- Chặn nạp trực tiếp khi các cổng dịch vụ local 5001–5005 đang được sử dụng.
- Trước khi nạp, sao lưu SQLite bằng Backup API vào
  `%LOCALAPPDATA%\RentalSystem\demo-backups\<timestamp>`.
- Kết thúc lệnh sẽ in đường dẫn backup và file `demo-manifest.json` chứa danh
  sách tài khoản, phòng, chủ trọ, trạng thái và tổng số bản ghi.
- Database, backup và manifest ở trên không được đưa lên Git. Máy khác tạo lại
  bộ mẫu; các thao tác demo sau đó trên hai máy không tự đồng bộ.

## Kiểm tra bằng bản sao

`--data-root` chỉ định thư mục có các thư mục con `auth-service`, `room-service`,
`contract-service`, `billing-service`, `commerce-service`. Mỗi thư mục chứa
database cùng tên dịch vụ (`auth.db`, ...). Dùng các bản sao SQLite nhất quán,
không copy file đang ghi mà bỏ qua WAL.

```powershell
dotnet run --project tools/DemoData -- --apply --data-root C:\Temp\rental-demo-copies
python tools/DemoData/verify.py C:\Temp\rental-demo-copies C:\path\to\backup
```

Trình kiểm tra dùng thư viện chuẩn Python, đối chiếu dữ liệu cũ trong backup,
liên kết khách/phòng/chủ trọ, tổng hóa đơn/thanh toán, giá vốn của đơn mẫu và
tính toàn vẹn SQLite. Lệnh không có `--apply` chỉ hiển thị hướng dẫn.
