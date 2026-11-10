# Hệ Thống Quản Lý Phòng Trọ Theo Kiến Trúc Hướng Dịch Vụ (SOA)

Hệ thống quản lý chuỗi phòng trọ và tích hợp thương mại dịch vụ tiện ích nội khu, xây dựng trên nền tảng **ASP.NET Core (.NET 8)**.

---

## 1. Mục tiêu và Điểm nổi bật
* **Kiến trúc tách biệt Backend & Frontend:** Backend cung cấp RESTful Services độc lập; Frontend đóng vai trò Service Consumer kết nối qua HTTP, đảm bảo tính liên kết lỏng (Loose Coupling).
* **Quản lý đa chi nhánh & Phòng trọ:** Quản lý nhiều cơ sở/dãy trọ, bản đồ vị trí và trạng thái phòng theo thời gian thực.
* **Hợp đồng nhiều người ở:** Hỗ trợ quản lý người ký đại diện cùng danh sách các thành viên ở chung phòng.
* **Tự động hóa thanh toán:** Ghi chỉ số điện nước, phát hành hóa đơn định kỳ kèm **mã VietQR tự động**.
* **Thương mại dịch vụ & Đối soát Lãi/Lỗ:** Đặt mua tiện ích nội khu (nước uống, vệ sinh, giặt ủi) và đối soát chi phí nhà cung cấp (EVN, Cấp nước, Mạng) để tính biên lợi nhuận ròng cho chủ trọ.

---

## 2. Cấu trúc Dự án

```text
rental-management-system-soa/
├── RentalSystem.slnx              # File Solution gom Backend và Frontend
├── README.md                      # Tài liệu mô tả dự án
│
├── backend/                       # ASP.NET Core Web API + SQLite (Port :5000)
│   ├── Controllers/               # Tầng tiếp nhận API Endpoints
│   ├── Services/                  # Tầng xử lý logic nghiệp vụ dịch vụ (SOA)
│   ├── Models/
│   │   ├── Entities/              # Các thực thể ánh xạ CSDL SQLite (Code-First)
│   │   └── DTOs/                  # Đối tượng truyền nhận dữ liệu API
│   ├── Data/                      # AppDbContext cấu hình SQLite
│   └── Common/                    # ApiResponse chuẩn hóa, BaseEntity, Constants
│
└── frontend/                      # ASP.NET Core MVC - UI Consumer (Port :5001)
    ├── Controllers/               # Điều hướng giao diện và gọi API từ Backend
    ├── Views/                     # Giao diện Razor (.cshtml)
    ├── Models/                    # ViewModels cho giao diện
    └── Services/                  # BackendApiClient giao tiếp HTTP sang Backend
```

---

## 3. Công nghệ Sử dụng
* **Backend:** ASP.NET Core Web API (.NET 8), Entity Framework Core, SQLite
* **Frontend:** ASP.NET Core MVC, Razor Views, Bootstrap 5
* **Bảo mật:** JWT (JSON Web Token), BCrypt Password Hashing, Phân quyền RBAC (`ADMIN`, `LANDLORD`, `TENANT`)
* **Chuẩn thanh toán:** VietQR (Napas247)

---

## 4. Chuẩn Định Dạng Phản Hồi API (API Envelope)
Mọi API trả về từ Backend đều sử dụng lớp bọc chuẩn `ApiResponse<T>`:
```json
{
  "success": true,
  "message": "Thao tác thành công",
  "data": { ... },
  "statusCode": 200
}
```

---

## 5. Hướng dẫn Chạy Dự án (Local)
1. **Build Solution:**
   ```bash
   dotnet build RentalSystem.slnx
   ```
2. **Khởi chạy Backend API (`http://localhost:5000/swagger`):**
   ```bash
   cd backend
   dotnet run
   ```
3. **Khởi chạy Frontend Web (`http://localhost:5001`):**
   ```bash
   cd frontend
   dotnet run
   ```
