# Theo dõi giao dịch SOA

MVP dành cho Admin: theo dõi kích hoạt, thanh lý và phục hồi hợp đồng. Lưu mã
giao dịch, hợp đồng, người thực hiện, thời gian, kết quả, mã HTTP cuối và các
bước gọi Auth/Room/Billing. Không lưu JWT, mật khẩu, CCCD, nội dung HTTP.

Contract sở hữu nhật ký SQLite riêng cạnh database nghiệp vụ
(`<database>.soa.db`), cấu hình thay thế bằng `ConnectionStrings__SoaJournal`.
Tách file giúp ghi bước ngay cả khi transaction nghiệp vụ đang giữ khóa SQLite.
Schema nhật ký được khởi tạo riêng, không sửa/xóa dữ liệu Contract đang có.

UI sáng/xanh ngọc theo portal, danh sách có lọc/phân trang và trang timeline
từng bước. Hiển thị refresh thủ công và tự làm mới khi giao dịch chưa kết thúc.
Admin phục hồi qua endpoint hiện có, có xác nhận; ghi một giao dịch phục hồi
mới thay vì ghi đè giao dịch cũ. Khóa thao tác cùng hợp đồng trong một instance
để tránh phục hồi khi thao tác trước vẫn đang chạy.

Không gọi đây là tracing toàn hệ thống hay giao dịch phân tán ACID. Khi tiến
trình chết, nhật ký RUNNING và bước chưa kết thúc vẫn được giữ nguyên để đối
soát. Không tự suy diễn một HTTP timeout là thao tác từ xa chưa xảy ra.

Kiểm chứng: unit test nhật ký/persistence; HTTP test quyền Admin và lọc dữ liệu;
luồng thật thành công/thất bại/phục hồi với các DB và cổng tạm; browser smoke
test desktop/mobile. Không thêm package mới và không tạo công tắc gây lỗi ở
production. Demo lỗi bằng dừng dịch vụ hoặc stub test có kiểm soát.

## Sử dụng

Chạy `run_all_services.bat`, đăng nhập Admin và chọn **Giao dịch SOA & Phục hồi**
hoặc mở `/SoaMonitor`. Nhật ký chỉ ghi các lần kích hoạt, thanh lý, phục hồi từ
khi tính năng được bật; không dựng lại lịch sử cũ. Mỗi bước hiển thị mã HTTP
nếu đã nhận được phản hồi từ dịch vụ, thời gian và kết quả nghiệp vụ.

Chỉ hiện phục hồi khi hợp đồng đang ACTIVATING, TERMINATING hoặc
RECOVERY_REQUIRED và không có thao tác đang chạy trong instance hiện tại.
Đối soát trạng thái trước khi chọn ACTIVE hoặc DRAFT. Lần phục hồi được lưu
thành giao dịch riêng và chuyển tới timeline mới; lịch sử lỗi vẫn giữ nguyên.
Khóa trong bộ nhớ phù hợp một instance Contract; cần khóa phân tán nếu triển
khai nhiều instance. Chưa có chính sách tự xóa nhật ký.

## Kiểm tra

```powershell
dotnet test tests/contract-service.tests --filter 'FullyQualifiedName~Soa'
```

`SoaRecoveryScenarioTests` dùng cổng và database tạm: Auth cấp tài khoản thành
công, Room trả 503, Auth hoàn tác trả 503; Admin phục hồi về DRAFT rồi kích
hoạt lại thành công. Test xác minh mã tương quan, HTTP từng bước, không lộ mật
khẩu và ba nhật ký độc lập. Không gây lỗi trên dữ liệu đang chạy.

Để chạy thêm trình duyệt Edge, đặt `RENTAL_UI_PLAYWRIGHT_MODULE` tới thư mục
module Playwright đã cài, rồi chạy test trên. Script `tests/soa-monitor-smoke.cjs`
kiểm tra danh sách, timeline, phục hồi qua form và bố cục mobile; ảnh chụp nằm
trong thư mục tạm với tên `rental-soa-*.png`.
