# Bộ kiểm thử nghiệp vụ với dữ liệu riêng

Chạy từ thư mục chứa `RentalSystem.slnx`.

```powershell
dotnet test tests/contract-service.tests --filter FullyQualifiedName~RentalLifecycleTests
```

Test khởi động Auth, Room, Billing và Contract thật trên các cổng loopback tạm,
mỗi dịch vụ có SQLite riêng trong thư mục tạm. Các tiến trình do test tạo được
dừng khi kết thúc, dữ liệu tạm được xóa. Không cần tắt dịch vụ demo 5000–5006.
Test dùng danh tính và khóa ký dành riêng cho test, không dùng tài khoản thật.
Không cấu hình SMTP hoặc gửi email ra ngoài.

## Các bước đã tự động hóa qua HTTP

1. Tạo phòng và hồ sơ khách thuê mới.
2. Lập hợp đồng nháp, kích hoạt qua Auth và Room thật.
3. Xác nhận hợp đồng ACTIVE.
4. Ghi điện/nước và phát hành hóa đơn.
5. Thử thanh lý khi còn nợ, yêu cầu bị từ chối.
6. Ghi nhận thanh toán đủ với idempotency key.
7. Thanh lý, xác nhận hợp đồng ENDED và phòng AVAILABLE.
8. Xác nhận tài khoản khách thuê đã bị khóa ở Auth.

Các test lỗi phụ thuộc, phân quyền, thanh toán lặp và phân trang nằm trong bộ
test hồi quy. Chạy tất cả bằng `dotnet test RentalSystem.slnx`.

## Chatbot

```powershell
dotnet test tests/rag-service.tests
```

Bộ này kiểm tra truy xuất FAQ, quyền truy cập và xử lý lỗi bằng phản hồi mô hình
giả lập. Nó không chứng minh chất lượng câu trả lời của Ollama thật.

Để kiểm tra mô hình thật, bật Ollama và dịch vụ demo, đăng nhập khách thuê rồi
hỏi “Vòi nước bị rò thì báo ở đâu?”. Mong đợi hướng dẫn báo hỏng kèm nguồn FAQ.
Thử thêm câu ngoài phạm vi và tình huống Ollama tắt để kiểm tra thông báo lỗi.
Không dùng thông tin cá nhân thật trong câu hỏi thử.

## Giới hạn

### Kiểm tra UI tùy chọn

Nếu máy đã có Playwright và Edge, đặt `RENTAL_UI_PLAYWRIGHT_MODULE` bằng đường
dẫn module Playwright có sẵn rồi chạy test `RentalLifecycleTests`. Test sẽ mở
thêm Frontend trên cổng tạm và chạy `tests/ui-smoke.cjs` để kiểm tra đăng nhập
ba role, quyền giao diện, route rút gọn và tràn ngang trên màn hình 390px.
Ảnh kết quả nằm trong thư mục tạm với tên `rental-ui-smoke-<tài khoản>.png`.
Không cài dependency tự động. Khi không đặt biến này, test chỉ kiểm tra API.

Chưa có bài đo tải. Khi tiến trình bị dừng trong lúc kích hoạt/thanh lý,
trạng thái ACTIVATING hoặc TERMINATING được giữ để Admin đối soát. Các lỗi
phục hồi được đánh dấu RECOVERY_REQUIRED, có thao tác phục hồi trong chi tiết
hợp đồng dành cho Admin. Đây không phải giao dịch ACID giữa các dịch vụ.
