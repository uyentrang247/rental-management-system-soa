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
| **RAG Service** | `services/rag-service/` | `http://localhost:5006` | `rag.db` | Kho tri thức nội quy đa chủ trọ/chi nhánh (`.docx`, `.pdf`, `.md`, `.txt`) & Chatbot Hybrid RAG hỏi đáp cho khách thuê |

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
│   └── appsettings.json               # Cấu hình ServiceUrls (:5001 - :5006)
│
└── services/                          # Danh mục các Microservices độc lập
    ├── auth-service/                  # Dịch vụ Xác thực & Người dùng (:5001, auth.db)
    ├── room-service/                  # Dịch vụ Quản lý Phòng & Cơ sở (:5002, room.db)
    ├── contract-service/              # Dịch vụ Hợp đồng & Khách thuê (:5003, contract.db)
    ├── billing-service/               # Dịch vụ Điện nước & Hóa đơn (:5004, billing.db)
    ├── commerce-service/              # Dịch vụ Thương mại & Tiện ích (:5005, commerce.db)
    └── rag-service/                   # Kho tri thức nội quy & Chatbot Hybrid RAG (:5006, rag.db)
```

---

## 4. Quy ước API và phân quyền

### Trạng thái tài khoản và đồng bộ

Room, Contract, Billing, Commerce và RAG xác minh tài khoản qua Auth trên mỗi
request đã xác thực. Tài khoản đã khóa trả 401, Auth không truy cập được trả
503. Cấu hình `ServiceUrls__AuthService` cho từng dịch vụ ngoài máy phát triển.
Không dùng cache trạng thái tài khoản, vì vậy khóa tài khoản có hiệu lực ngay
với request mới, đổi lại mỗi request cần thêm một lời gọi nội bộ.

Thanh lý yêu cầu hóa đơn của đúng hợp đồng trong tháng trả phòng đã thanh toán
đủ và chỉ số điện/nước cuối khớp kỳ đã chốt. Trạng thái ACTIVATING/TERMINATING
ghi nhận thao tác đang đồng bộ; RECOVERY_REQUIRED cần Admin đối soát và phục
hồi từ trang chi tiết hợp đồng. Không tự báo thành công khi đồng bộ thất bại.

Admin có quyền xem phiếu bảo trì toàn hệ thống, thao tác tiếp nhận/hoàn tất vẫn
thuộc chủ trọ phụ trách. Trang báo cáo Lãi/Lỗ ròng (P&L) `/Profit/Index` chỉ dành
cho chủ trọ (`LANDLORD`, lọc theo `LandlordId` từ JWT), tổng hợp liên dịch vụ
gồm doanh thu thực thu từ Billing (hóa đơn đã `PAID`) + đơn dịch vụ nội khu đã
thu (có snapshot giá vốn) trừ chi phí nhà cung cấp (EVN/Nước/Rác) và chi phí sửa
chữa chủ trọ chịu. Phí sửa chữa khách chịu (`tenantCharge`) tự động kéo sang
Billing khi xuất hóa đơn và ghi nhận thanh toán theo giao dịch đã được chủ trọ đối soát.

### Thanh toán VietQR không cần cổng thanh toán

VietQR điền sẵn tài khoản, số tiền và mã hóa đơn. Trước khi dùng tiền thật, chủ trọ phải cấu hình và kiểm tra tài khoản ngân hàng nhận tiền; giá trị mặc định trong cấu hình chỉ dành cho demo. Quét QR hoặc mở ảnh QR không tự chuyển hóa đơn sang đã thu. Chủ trọ kiểm tra giao dịch trong ứng dụng ngân hàng, đối chiếu mã hóa đơn và số tiền, rồi chọn **Xác nhận đã nhận tiền**. Với chuyển khoản, nhập mã và thời gian giao dịch; hệ thống lưu người xác nhận, chống ghi trùng mã giao dịch và hỗ trợ thu một phần.

Webhook bên ngoài và nút mô phỏng đều **tắt mặc định**. Chỉ khi demo luồng mô phỏng, đặt `Payments__EnableDemoWebhook=true` cho **cả Frontend và Billing Service** trước khi khởi động lại hai tiến trình. Không dùng mô phỏng để xác nhận tiền thật. Nếu sau này tích hợp nhà cung cấp webhook thực, cần bật riêng `Payments__EnableExternalWebhook=true`, cấu hình `Webhook__Secret` an toàn và xác minh định dạng/chữ ký theo nhà cung cấp trước khi sử dụng.

### Phân quyền Room API

Các endpoint `/api/rooms` và `/api/branches` yêu cầu JWT Bearer do Auth cấp.
Room xác minh chữ ký, issuer, audience, hạn token và user ID dương, không nhận
danh tính qua `X-User-Id` hoặc `X-User-Role`. Token thiếu/sai/hết hạn trả 401.
ADMIN và LANDLORD được quản lý phòng, chi nhánh và danh sách chờ. LANDLORD chỉ
quản lý dữ liệu thuộc mình. TENANT được xem phòng/chi nhánh và
đăng ký chờ, không được xem danh sách chờ hoặc sửa dữ liệu quản lý. Role ngoài
ba role này bị từ chối với 403. `/api/health` vẫn công khai.

Trong Development, Room đọc cấu hình JWT mẫu từ Auth. Ở môi trường khác,
cần đặt `Jwt__Key`, `Jwt__Issuer`, `Jwt__Audience` giống Auth. Billing và Contract
chuyển tiếp Bearer token của request hiện tại khi gọi Room, có thể cấu hình
đích gọi bằng `ServiceUrls__RoomService`.

Kiểm tra hồi quy phân quyền bằng `dotnet test tests/room-service.tests`.
Các test HTTP chạy một Room instance trên cổng tạm và SQLite riêng trong thư
mục tạm, không dùng dữ liệu phòng đang chạy ở cổng 5002.

### Cổng khách vãng lai (Guest), giữ chỗ 24 giờ và chống thu tiền trùng

Người dùng chưa đăng nhập (`Guest`) truy cập `/` được mở thẳng **Cổng tìm phòng
trọ công khai** (`GuestHome`) và liên kết tới bản đồ tương tác `/Rooms/Map` mà
không cần đăng nhập; hỗ trợ tìm theo địa điểm bất kỳ (Nominatim / Photon) hoặc
định vị GPS, xem phòng trống, **Giữ chỗ 24h** và **Đăng ký chờ (Waitlist FIFO)**
công khai. Hệ thống chống giữ nhiều phòng cùng lúc bằng ràng buộc **mỗi số điện
thoại chuẩn hóa (`0...` / `+84...`) chỉ giữ tối đa 1 phòng còn hiệu lực** (kết
hợp `ReservedByUserId` với unique index trong Room DB nếu đã đăng nhập). Hết
hạn, giải phóng hoặc kích hoạt hợp đồng sẽ tự xóa liên kết giữ chỗ. Đây là kiểm
soát chống spam theo SĐT/tài khoản, chưa phải xác minh OTP. Danh sách chờ ưu
tiên liên hệ FIFO; chưa tự cấp quyền đặt phòng độc quyền.

Thanh toán dùng `IdempotencyKey` cùng hóa đơn, số tiền, phương thức, ghi chú
và tài khoản ghi nhận. Retry đúng payload trả lại phiếu thu đã có, không đổi
thời điểm thu. Tái sử dụng key với payload hoặc người ghi nhận khác trả 409,
không trả dữ liệu phiếu thu cũ. Phương thức và key được chuẩn hóa trước khi
đối chiếu; giao dịch đồng thời được kiểm tra lại trong transaction SQLite.

### Phân quyền Contract API

`/api/contracts` yêu cầu JWT cùng cấu hình và cách xác minh như Room. LANDLORD
chỉ xem và thao tác hợp đồng của mình (gồm tạo/sửa biên bản bàn giao qua
`GET/POST/PUT /api/contracts/{id}/handovers`, xem bảng quyết toán cấn trừ cọc
`GET /api/contracts/{id}/settlement` và thanh lý qua `POST /api/contracts/{id}/terminate`).
TENANT chỉ xem hợp đồng, biên bản bàn giao và thành viên của hợp đồng gắn với
tài khoản mình, không được tạo/kích hoạt/gia hạn/thanh lý hoặc thay đổi thành
viên. ADMIN được giám sát toàn bộ hợp đồng và phục hồi trạng thái qua `/recover`,
không trực tiếp thanh lý hợp đồng thay chủ trọ (`POST /terminate` chỉ dành cho
`LANDLORD`).
`/api/tenants` chỉ dành cho ADMIN và LANDLORD, dữ liệu của LANDLORD được giới
hạn theo ID trong JWT. Không thể đổi phạm vi dữ liệu bằng query hoặc header.
Hồ sơ khách thuê và hợp đồng mới của LANDLORD nhận owner ID từ JWT.

Room trả lỗi hoặc không kết nối được thì Contract không coi phòng là còn trống.
Commerce và Billing chuyển tiếp token người gọi sang Contract qua địa chỉ
`ServiceUrls__ContractService`. Ngoài Development, đặt ba biến `Jwt__Key`,
`Jwt__Issuer`, `Jwt__Audience` của Contract khớp Auth.
Chạy kiểm tra bằng `dotnet test tests/contract-service.tests`.

### Phân quyền & Kiến trúc RAG API

`rag-service` lưu trữ độc lập trên `rag.db` (SQLite + FTS5 BM25 + vector embedding) và tuân thủ cô lập dữ liệu **Đa chủ trọ × Đa chi nhánh** ngay ở tầng truy xuất (Metadata Pre-Filtering):

- **Quản lý kho tri thức (`/api/rag/documents`, trang `/Knowledge`):** Chỉ dành cho `ADMIN` và `LANDLORD` (`TENANT` bị từ chối với `403`). Chủ trọ có thể tải lên tệp `.docx`, `.pdf`, `.md`, `.txt` hoặc nhập trực tiếp nội quy theo từng chi nhánh (`BranchId`) hoặc toàn chuỗi (`BranchId = null`), hệ thống tự động chia đoạn theo cấu trúc (Structure-Aware Chunking), quản lý phiên bản (`Version`, tự lưu trữ bản cũ khi cập nhật) và vector hóa bằng `bge-m3`. Chủ trọ chỉ xem, sửa, xóa tài liệu và xem danh sách câu hỏi chưa có thông tin thuộc phạm vi `LandlordId` của mình.
- **Hỏi đáp khách thuê (`/api/rag/ask`, `/api/rag/history`):** Chỉ dành cho `TENANT`. Mỗi câu hỏi đều chuyển tiếp Bearer token sang `contract-service` (`GET /api/contracts?status=ACTIVE`) để xác định đúng `LandlordId`, `BranchId` và mã phòng đang thuê; chỉ truy xuất tài liệu công khai hệ thống và nội quy của đúng chủ trọ/chi nhánh đó (ưu tiên tài liệu riêng cấp chi nhánh).
- **Xử lý truy vấn & Kiểm chứng đầu ra:** Kết hợp `QueryRouter` (xử lý xã giao, chặn prompt injection/câu hỏi ngoài phạm vi, mở rộng từ khóa chung chung kèm gợi ý, chuẩn hóa tiếng Việt viết tắt và bám ngữ cảnh hội thoại nhiều lượt), `HybridRetriever` (SQLite FTS5 BM25 + Cosine Similarity gộp bằng RRF) và `AnswerVerifier` (hậu kiểm nguồn trích dẫn và số liệu giá tiền/giờ giấc chống bịa đặt).
- **Cơ chế Multi-Provider LLM (`Llm:Provider = Auto`) & Response Cache:** Ưu tiên gọi **NVIDIA NIM** (`nvidia/nemotron-3.5-lightning-30b-a3b`, cấu hình qua `.\tools\Set-NvidiaApiKey.ps1`) → **Google Gemini API** (qua header `x-goog-api-key`) → **Ollama cục bộ** (`qwen3:1.7b`, CPU-safe offline) khi không có key, mất mạng hoặc hết hạn mức. Kết hợp **Scoped In-Memory Response Cache (`RagResponseCache`)** cô lập cứng theo `LandlordId + BranchId + NormalizedQuery` và tự động xóa cache khi thêm/cập nhật/xóa tài liệu nội quy.
- Chạy kiểm tra phân hệ bằng `dotnet test tests/rag-service.tests`.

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
Lệnh sẽ tự động mở 7 cửa sổ dòng lệnh riêng biệt tương ứng với 6 dịch vụ Web API và 1 Cổng thông tin Frontend.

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
   cd services/rag-service && dotnet run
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
* **RAG Service Swagger:** [http://localhost:5006/swagger](http://localhost:5006/swagger)

## 7. Chạy chatbot hỏi đáp (RAG) trên máy Windows khác

### Chuẩn bị máy

- Cài **.NET 8 SDK x64** để build và chạy đồng nhất toàn bộ 6 microservices, frontend và 5 project test (`net8.0`). Kiểm tra bằng `dotnet --list-sdks` và `dotnet --list-runtimes`. [SDK .NET 8](https://dotnet.microsoft.com/en-us/download/dotnet/8.0)
- Cài Ollama và mở ứng dụng để chạy nền. Trong PowerShell, tải mô hình embedding và mô hình LLM dự phòng cục bộ một lần, rồi kiểm tra bằng `ollama list`:
  ```powershell
  ollama pull bge-m3
  ollama pull qwen3:1.7b
  ```
- *(Tùy chọn – khuyến nghị để phản hồi nhanh trên máy không có GPU rời)* Cấu hình key cloud ngoài Git bằng `dotnet user-secrets`:
  - **Ưu tiên 1 – NVIDIA NIM:** chạy `.\tools\Set-NvidiaApiKey.ps1` (hoặc đặt biến môi trường `Nvidia__ApiKey`).
  - **Ưu tiên 2 – Gemini API:**
    ```powershell
    cd services/rag-service
    dotnet user-secrets set "Gemini:ApiKey" "<YOUR_GEMINI_API_KEY>"
    ```
  Nếu không đặt key, hệ thống tự động chạy hoàn toàn offline bằng Ollama `qwen3:1.7b`.

### Chạy thử

Từ thư mục chứa `RentalSystem.slnx`, chạy trong PowerShell hoặc Terminal của Rider:

```powershell
.\run_all_services.bat
```

Giữ các cửa sổ dịch vụ mở. Mở [Cổng công khai cho Guest](http://localhost:5000/) (`GuestHome` / `/Rooms/Map`), kiểm tra [RAG Health](http://localhost:5006/api/health) và [trang đăng nhập](http://localhost:5000/Auth/Login). Các dịch vụ tự tạo cơ sở dữ liệu cục bộ kèm dữ liệu mẫu đa chủ trọ/chi nhánh (`chutro`, `chutro2`, `chutro3` và `khachthue`, `khachthue2`, `khachthue3`, `khachthue4`; mật khẩu mẫu trong `services/auth-service/Program.cs`).

- Đăng nhập bằng tài khoản chủ trọ (`chutro`, `chutro2`, `chutro3`) và mở mục **Kho tri thức Chatbot** (`/Knowledge`) để xem hoặc tải lên tệp nội quy `.docx`/`.pdf`/`.md`/`.txt` theo chi nhánh.
- Đăng nhập bằng tài khoản khách thuê (`khachthue`, `khachthue2`, `khachthue3`, `khachthue4`), bấm nút **Hỏi đáp** ở góc dưới bên phải để đặt câu hỏi về nội quy, giá điện nước, giờ đóng cổng hoặc hướng dẫn sử dụng cổng cư dân.

RAG gọi Ollama tại `127.0.0.1:11434` (có thể đổi bằng `Ollama__BaseUrl`, `Ollama__Model`, `Ollama__EmbeddingModel`) và chọn chế độ sinh câu trả lời qua `Llm__Provider` (`Auto`, `Nvidia`, `Gemini`, hoặc `Ollama`). Ở môi trường ngoài Development, cấu hình `Jwt__Key`, `Jwt__Issuer`, `Jwt__Audience` và `ServiceUrls__ContractService` của RAG khớp với Auth và Contract.
