# Hệ Thống Quản Lý Chuỗi Phòng Trọ & Tiện Ích Nội Khu

Hệ thống quản lý chuỗi phòng trọ và tích hợp thương mại dịch vụ tiện ích nội khu, được thiết kế và triển khai trên nền tảng **ASP.NET Core (.NET 8)** theo **Kiến Trúc Hướng Dịch Vụ (Service-Oriented Architecture - SOA)**.

---

## 1. Kiến Trúc Hệ Thống (SOA Architecture)

Hệ thống tuân thủ các nguyên tắc cốt lõi của Kiến trúc Hướng Dịch Vụ và Microservices:

* **Tính Tự Trị Của Dịch Vụ (Service Autonomy):** Mỗi phân hệ nghiệp vụ là một dịch vụ Web API hoạt động độc lập, có tiến trình thực thi riêng và lắng nghe trên cổng (port) riêng biệt.
* **Cơ Sở Dữ Liệu Độc Lập (Database-per-Service):** Mỗi dịch vụ sở hữu và toàn quyền quản lý tệp cơ sở dữ liệu SQLite riêng biệt. Không thực hiện truy vấn kết nối bảng (JOIN) trực tiếp giữa các cơ sở dữ liệu.
* **Liên Kết Lỏng (Loose Coupling):** Các dịch vụ trao đổi thông tin thông qua giao thức chuẩn **HTTP/RESTful JSON** và mã định danh nghiệp vụ logic (Correlation ID).
* **Cổng Giao Tiếp Thống Nhất (Smart API Gateway & Frontend):** Giao diện Web (ASP.NET Core MVC) đóng vai trò Service Consumer và Gateway, tự động định tuyến các yêu cầu nghiệp vụ đến các dịch vụ chuyên biệt tương ứng.
* **Chuẩn Hóa Phản Hồi (API Envelope Standard):** Toàn bộ API trả về cấu trúc thống nhất `ApiResponse<T>` đảm bảo tính nhất quán trên toàn chuỗi dịch vụ.

---

## 2. Danh Mục Dịch Vụ & Phân Bổ Cổng (Port Mapping)

| Thành phần Dịch vụ | Dự án | Cổng (Port) | CSDL SQLite | Chức năng nghiệp vụ chính |
| :--- | :--- | :--- | :--- | :--- |
| **Frontend Web Portal** | `frontend/` | `http://localhost:5000` | Session Cache | Giao diện quản trị & khách thuê, định tuyến API Gateway |
| **Auth & Identity Service** | `services/auth-service/` | `http://localhost:5001` | `auth.db` | Xác thực JWT, mã hóa BCrypt, phân quyền RBAC và quản lý tài khoản |
| **Room & Property Service** | `services/room-service/` | `http://localhost:5002` | `room.db` | Quản lý chuỗi chi nhánh, loại phòng, danh mục phòng và trạng thái phòng |
| **Contract Service** | `services/contract-service/` | `http://localhost:5003` | `contract.db` | Quản lý hợp đồng thuê, người ký đại diện, khách ở ghép và biên bản bàn giao |
| **Billing & Utility Service** | `services/billing-service/` | `http://localhost:5004` | `billing.db` | Ghi nhận chỉ số điện/nước, tự động tính hóa đơn và thanh toán VietQR |
| **Commerce & Settlement Service** | `services/commerce-service/` | `http://localhost:5005` | `commerce.db` | Đặt tiện ích nội khu, quản lý đơn hàng dịch vụ và đối soát chi phí đối tác |

---

## 3. Cấu Trúc Dự Án

```text
rental-management-system-soa/
├── RentalSystem.slnx                  # Solution chứa toàn bộ các Service và Frontend
├── README.md                          # Tài liệu kiến trúc và hướng dẫn vận hành
├── run_all_services.bat               # Script khởi chạy đồng thời toàn bộ hệ sinh thái dịch vụ
│
├── frontend/                          # ASP.NET Core MVC - UI Consumer & API Gateway (:5000)
│   ├── Controllers/                   # Điều hướng giao diện người dùng
│   ├── Views/                         # Giao diện Razor (.cshtml)
│   ├── Services/                      # BackendApiClient (Smart Routing)
│   └── appsettings.json               # Cấu hình ServiceUrls (:5001 - :5005)
│
└── services/                          # Danh mục các Microservices độc lập
    ├── auth-service/                  # Dịch vụ Xác thực & Người dùng (:5001, auth.db)
    ├── room-service/                  # Dịch vụ Quản lý Phòng & Cơ sở (:5002, room.db)
    ├── contract-service/              # Dịch vụ Hợp đồng & Khách thuê (:5003, contract.db)
    ├── billing-service/               # Dịch vụ Điện nước & Hóa đơn (:5004, billing.db)
    └── commerce-service/              # Dịch vụ Thương mại & Tiện ích (:5005, commerce.db)
```

---

## 4. Chuẩn Định Dạng Dữ Liệu API (API Envelope)

Tất cả các dịch vụ trả về dữ liệu theo cấu trúc chuẩn:

```json
{
  "success": true,
  "message": "Thao tác thành công",
  "data": { ... },
  "statusCode": 200
}
```

---

## 5. Hướng Dẫn Vận Hành Hệ Thống

### 5.1. Khởi chạy nhanh toàn bộ hệ thống (Khuyên dùng)
Chạy tệp batch tự động trên môi trường Windows:
```cmd
run_all_services.bat
```
Lệnh sẽ tự động mở 6 cửa sổ dòng lệnh riêng biệt tương ứng với 5 dịch vụ Web API và 1 Cổng thông tin Frontend.

### 5.2. Khởi chạy thủ công từng thành phần
1. **Biên dịch toàn bộ giải pháp:**
   ```bash
   dotnet build RentalSystem.slnx
   ```
2. **Khởi chạy từng Microservice:**
   ```bash
   cd services/auth-service && dotnet run
   cd services/room-service && dotnet run
   cd services/contract-service && dotnet run
   cd services/billing-service && dotnet run
   cd services/commerce-service && dotnet run
   ```
3. **Khởi chạy Frontend Web:**
   ```bash
   cd frontend && dotnet run
   ```

---

## 6. Địa Chỉ Truy Cập Dịch Vụ & Tài Liệu API (Swagger)

* **Giao diện Web:** [http://localhost:5000](http://localhost:5000)
* **Auth Service Swagger:** [http://localhost:5001/swagger](http://localhost:5001/swagger)
* **Room Service Swagger:** [http://localhost:5002/swagger](http://localhost:5002/swagger)
* **Contract Service Swagger:** [http://localhost:5003/swagger](http://localhost:5003/swagger)
* **Billing Service Swagger:** [http://localhost:5004/swagger](http://localhost:5004/swagger)
* **Commerce Service Swagger:** [http://localhost:5005/swagger](http://localhost:5005/swagger)
