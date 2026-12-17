# RAG: trạng thái hợp đồng và health check

## Trạng thái hợp đồng

RAG chuyển tiếp JWT khách thuê đến Contract Service để xác minh phạm vi tài liệu.
Chỉ phản hồi thành công có danh sách hợp đồng rỗng mới được xem là không có
hợp đồng ACTIVE. Mất kết nối, timeout, lỗi HTTP, JSON lỗi hoặc envelope thiếu
`success/data` trả 503 và lời nhắc thử lại; không ghi câu trả lời sai vào lịch sử.
401/403 giữ đúng ý nghĩa phiên đăng nhập/quyền truy cập. `contractId` không nằm
trong danh sách của khách trả 404, không tự chọn hợp đồng khác. Nếu có nhiều
hợp đồng ACTIVE, API yêu cầu chọn `contractId` (409).

## Kiểm tra vận hành

- `GET /api/health`: liveness, HTTP 200, `status: Alive`. Tiến trình đang phục vụ
  HTTP; kết quả này không khẳng định chatbot đã đủ điều kiện trả lời.
- `GET /api/health/ready`: readiness, HTTP 200 khi có thể phục vụ hoặc chỉ còn
  tìm kiếm BM25 (`Degraded`); HTTP 503 khi thiếu điều kiện bắt buộc (`Unhealthy`).

Readiness kiểm tra đọc database, số đoạn đang hoạt động, độ phủ vector đúng
model/cấu trúc blob, kết nối Auth/Contract và metadata mô hình sinh câu trả lời.
Ollama được kiểm tra qua danh sách model cài đặt, Gemini qua metadata model
nếu được chọn/cấu hình. Không gọi generate, không gửi câu hỏi/tài liệu khách.
Metadata sẵn sàng không bảo đảm quota hoặc inference ở lần gọi tiếp theo.

Embedding thiếu/model embedding offline vẫn có thể dùng BM25, nên báo
`Degraded` khi mô hình sinh câu trả lời và dịch vụ bắt buộc vẫn sẵn sàng.
Kết quả được cache 5 giây, các probe HTTP chạy song song với giới hạn mặc định
3 giây (`Rag:HealthProbeTimeoutSeconds`, 1–5 giây); đọc SQLite có timeout 1 giây.
Health endpoint không xác minh tài khoản người gọi, không lộ JWT, khóa API,
đường dẫn database, tài liệu hoặc thông tin khách thuê.

Dùng liveness để phát hiện tiến trình chết; dùng readiness trước khi demo và
cho giám sát khả năng phục vụ. Không cấu hình probe readiness lỗi thành
vòng lặp khởi động lại toàn bộ dịch vụ.

## Phản hồi nhanh cho hướng dẫn sử dụng

Sau khi xác minh phiên đăng nhập/phạm vi hợp đồng và kiểm tra guardrail, câu
hướng dẫn rõ ràng (báo hỏng, hủy phiếu, xem hóa đơn...) có thể trả nguyên văn
FAQ công khai đang hiệu lực, kèm nguồn (`retrievalMode: FaqExtractive`). Nhánh
này không cần gọi embedding hoặc LLM; lịch sử và feedback vẫn lưu bình thường.
Không cache câu trả lời khách thuê. FAQ được đọc lại từ phiên bản đang hoạt
động nên tài liệu bị sửa, lưu trữ hoặc xóa không để lại câu trả lời cũ.

Câu có giá/phí, số liệu, chủ đề nội quy hoặc nối tiếp mơ hồ vẫn đi qua RAG
đầy đủ và bộ hậu kiểm. FAQ riêng của một chủ trọ không được lấy vào nhánh
hướng dẫn công khai. System prompt của Ollama đã rút gọn; giữ giới hạn output
JSON để tránh cắt cụt câu trả lời và giữ nguyên quy tắc chứng cứ.

Câu hỏi biểu phí rõ ràng (giá điện/nước, phí gửi xe...) được trả thiếu bằng
chứng ngay nếu kho tài liệu theo quyền khách chỉ còn FAQ chung. Chỉ cần có
bất kỳ tài liệu khác phù hợp quyền truy cập, nhánh này không được áp dụng;
truy xuất và hậu kiểm vẫn chạy để không bỏ sót nội quy của cơ sở.

## Cấu hình dùng chung và dữ liệu demo

Mặc định `Llm:Provider=Nvidia`: ưu tiên NVIDIA Nemotron 3.5 Lightning; thiếu key
hoặc lỗi dịch vụ tự động dự phòng Ollama. Model local sinh câu trả lời
`qwen3:4b-instruct-2507-q4_K_M`; embedding vẫn là `bge-m3`.
`Ollama:GpuLayers=24` là cấu hình đã thử trên GTX 1650 4 GB: chia tải CPU/GPU,
không có nghĩa dùng 24 GPU. Timeout generation 120 giây dành chỗ cho lần tải
model đầu; giữ model trong bộ nhớ 30 phút. Lần đầu vẫn có thể chậm.

Máy không có GPU đặt `Ollama__GpuLayers=0`; có thể đặt `-1` để Ollama tự chọn
hoặc cấu hình số lớp theo VRAM thực tế. Muốn trở lại ưu tiên Gemini, đặt
`Llm__Provider=Auto` và cấu hình khóa riêng. Không lưu khóa API vào repository.
Cấu hình môi trường/đối số có thể ghi đè appsettings; xem `ollama ps` để xác nhận
model thật sự được offload, không chỉ dựa vào tên model hoặc GPU có mặt.

Development tự nạp FAQ và bốn nội quy mẫu còn thiếu. Các bản toàn chuỗi dùng
`LANDLORD_ALL`, BranchId null; cơ sở Ngô Mây có bản ghi đè riêng. Truy xuất giữ
nguyên cơ chế kế thừa/ghi đè trên dev. FAQ có sẵn không ngăn bổ sung nội quy
thiếu; seed không ghi đè tài liệu có sẵn và chạy lại không tạo bản trùng.

Production mặc định chỉ nạp FAQ. Có thể điều khiển bằng `Rag:SeedDemoPolicies`.
ID chủ trọ demo mặc định theo bộ tài khoản khởi tạo của nhóm (2/4/7); máy đã
có database khác có thể cấu hình `Rag:DemoLandlordIds:chutro`, `chutro2`,
`chutro3` theo ID thực, không dùng trùng ID giữa các chuỗi. Không đọc database
của service khác từ luồng request RAG. Database cũ không được tự động di trú
quyền sở hữu khi chạy ứng dụng; dùng công cụ offline sau khi sao lưu nếu cần.


## Context và đánh giá theo bài giảng

Context giữ nguyên nội dung của tối đa 4 child chunks, không cắt ở 700/1.100 ký tự.
Parent chỉ dùng khi chứa đầy đủ child và đủ gọn; bỏ qua parent cũ đúng ngưỡng
cắt 2.600 ký tự. Parent mới quá dài không lưu bản
cắt ngang. Ollama chọn cửa sổ theo kích thước UTF-8 của payload và phần dự phòng,
trần 32.768 token; payload vượt trần trả lỗi dịch vụ thay vì âm thầm cắt bằng chứng.
Cửa sổ lớn hơn có thể tăng RAM/độ trễ; cần đo model thật trên máy demo.
Không đổi model/provider mặc định hoặc nới hậu kiểm giá/phí.

Xem [công cụ đánh giá RAG](../../tools/RagEvaluation/README.md): 32 câu có nhãn
bằng chứng, thí nghiệm chunking/retrieval, Recall/Precision/MRR/nDCG, độ phủ context,
độ trễ và bảng chấm correctness/faithfulness/relevance. Test xUnit dùng embedding
giả để kiểm tra hồi quy; kết quả model thật nằm riêng ngoài Git.


## Từ chối khi thiếu chính sách và bảo vệ biểu phí

Sau retrieval, `EvidenceCoverage` kiểm tra độ phủ từ vựng của câu hỏi trên
child content theo quyền khách. Các yêu cầu giảm phí, thuê lâu năm, sơn lại
tường và một số đối tượng cụ thể phải thực sự xuất hiện trong bằng chứng.
Thiếu bằng chứng trả thông báo chưa đủ thông tin, không có nguồn, Grounded=false;
lịch sử ghi nhận chưa trả lời. Prompt cả Ollama/Gemini không suy diễn im lặng
của tài liệu thành cho phép, cấm hoặc không giảm giá.

Khi hậu kiểm bác câu model, fallback chỉ dùng đoạn tự nó đủ độ phủ với câu hỏi,
giữ nguyên nội dung gồm số tiền, đơn vị, điều kiện và ngoại lệ. Không lấy đoạn
đầu mặc định, không rút riêng hai dòng theo từ khóa. Nếu không có đoạn đủ phủ
thì từ chối thay vì gắn nhãn có căn cứ. Hậu kiểm giá/phí tiếp tục yêu cầu nguyên
đoạn nguồn, vì cùng số tiền không chứng minh cùng loại phí/đơn vị/điều kiện.
Câu hỏi quyền cho phép/cấm/ngoại lệ cũng phải giữ nguyên đoạn để không đảo
nghĩa hoặc bỏ điều kiện xin phép.

Đây là gate từ vựng bảo thủ, chưa phải mô hình kiểm tra entailment: có thể từ chối
nhầm cách diễn đạt mới hoặc chưa phát hiện mọi suy diễn tinh vi. Không coi ID
trích dẫn hợp lệ là bằng chứng câu trả lời đúng. Cần đánh giá model thật và tập
câu hỏi mới trước khi khẳng định chất lượng ngoài các ca kiểm thử.


## NVIDIA Nemotron 3.5 Lightning và API key local

`Llm:Provider=Nvidia` dùng `nvidia/nemotron-3.5-lightning-30b-a3b` qua
`https://integrate.api.nvidia.com/v1/chat/completions`. NVIDIA là provider chính;
Ollama 4B Instruct GPU24 vẫn dự phòng, embedding bge-m3 vẫn local. Chọn
`Llm__Provider=Ollama` nếu cần chạy hoàn toàn local; chế độ Auto/Gemini cũ vẫn
được giữ khi chọn rõ, không tự gửi câu hỏi sang Gemini trong chế độ Nvidia.

NVIDIA bật `EnableThinking=true`, `ReasoningBudget=512` và
`MaxOutputTokens=1536` để giữ đúng biên ngày, đơn vị và đính chính tiền đề sai.
Đây là cấu hình ưu tiên chất lượng; thời gian phản hồi tăng so với tắt thinking.
Hậu kiểm nguồn, số tiền, đơn vị và điều kiện vẫn áp dụng; suy luận nội bộ không
được hiển thị hoặc lưu. Có thể chỉnh ba khóa này trong cấu hình local.

`Nvidia:ExtractiveAnswers=true` bật trả lời bằng trích đoạn: NVIDIA chọn
`cited_chunk_ids` và quyết định có bằng chứng hay không; adapter lấy nguyên văn
child chunk đã truy xuất, không dùng lời diễn giải của model hoặc parent context.
Nguồn không hợp lệ hoặc model từ chối thì không trả đoạn thay thế. Cách này tránh
viết sai tên nội quy và đổi nghĩa điều kiện; đổi lại câu trả lời có thể dài và
chứa thêm quy định cùng mục. Đặt false chỉ khi muốn thử nghiệm lời văn model;
hậu kiểm vẫn hoạt động. Ưu đãi không có trong nguồn phải được từ chối; giá gài
trái biểu phí đã có bằng chứng được trả về đoạn biểu phí đúng.

### Lưu key một lần trên máy phát triển

1. Đăng nhập NVIDIA Build, mở model và Generate API Key.
2. Mở PowerShell tại root repository, chạy:

```powershell
.\tools\Set-NvidiaApiKey.ps1
```

3. Dán key ở lời nhắc ẩn ký tự rồi Enter. Không dán key vào chat, appsettings,
launchSettings, README hoặc commit. Script đọc SecureString và truyền JSON qua
stdin cho `dotnet user-secrets set`; key không nằm trong đối số process/lịch sử
câu lệnh. Không đổi execution policy máy. Nếu môi trường chặn script, có thể
lưu thủ công bằng trình sửa User Secrets của IDE thay vì tắt chính sách bảo vệ.

Project đã có UserSecretsId. Key `Nvidia:ApiKey` được lưu bên ngoài repository,
trong user profile; không ghi đè các secret khác. User Secrets dành cho development,
không mã hóa file tại chỗ. Rider chạy profile Development của rag-service sẽ nạp
secret qua WebApplication.CreateBuilder. Không chạy lệnh `user-secrets list` rồi
chia sẻ output vì lệnh đó có thể hiển thị toàn bộ key.

Khởi động lại RAG bằng profile rag-service trong Rider, hoặc:

```powershell
dotnet run --project services/rag-service
```

Biến môi trường thay thế: `Nvidia__ApiKey` (.NET configuration) hoặc
`NVIDIA_API_KEY`. Không truyền key trong URL. Deployment dùng cơ chế secrets
của host; User Secrets chỉ tự nạp ở Development. Muốn xóa key local:

```powershell
dotnet user-secrets remove "Nvidia:ApiKey" --project services/rag-service
```

### Dự phòng và kiểm tra

- Thiếu key: gọi Ollama trực tiếp, không thử một request cloud không xác thực.
- NVIDIA lỗi mạng, 401, 429, 5xx, timeout riêng, phản hồi JSON/schema thiếu hoặc
bị cắt: dự phòng Ollama đúng một lần, không retry cloud liên tục gây thêm quota.
- NVIDIA supported=false hợp lệ: giữ nguyên từ chối, không đổi model để đoán.
- Người gọi hủy request: không gọi Ollama thêm. Local cũng lỗi: trả lỗi dịch vụ
qua controller, không tạo đáp án giả.
- HTTPS và Bearer header; không theo redirect sang endpoint khác, không ghi key,
provider body hay câu hỏi/tài liệu vào log của client/fallback.
- Chỉ gửi question, tối đa 4 đoạn đã được lọc quyền, history gần nhất nếu thật
sự là follow-up. Nội dung này rời máy để đến NVIDIA; không gửi toàn bộ database.
Hậu kiểm giá/phí/đơn vị/điều kiện và luồng fallback nguyên nguồn vẫn áp dụng.

`GET http://localhost:5006/api/health/ready`: NVIDIA kiểm tra metadata bằng GET
/v1/models, không gọi generation. `nvidiaGeneration=ModelAccessible` nghĩa là
model được API liệt kê, chưa đảm bảo inference/quota ở request tiếp theo.
Thiếu key hoặc NVIDIA không truy cập được nhưng model local có sẵn: Ready=true,
Status=Degraded; không báo healthy cho provider cloud chưa hoạt động.
Cả hai không khả dụng: Unhealthy/503. Health không trả key hoặc nội dung tenant.

### Kiểm chứng tích hợp

- Test cũ tái hiện chế độ Nvidia bị đi nhầm sang Gemini đã thất bại trước sửa.
- 189 test RAG đạt sau tích hợp và smoke live: Bearer header/schema/context không cắt; 401,
429, 5xx, timeout, JSON/schema lỗi, phản hồi bị cắt; không fallback cho từ chối
hợp lệ hoặc caller cancellation; readiness có/không local và cloud.
- Smoke API thật khi chưa có key: HTTP 200 qua Ollama/HybridRrf, khoảng 18,9 giây;
readiness Degraded, Ready=true, không tuyên bố NVIDIA đang phục vụ.
- Helper PowerShell đã được parse và kiểm tra với mock dotnet/Read-Host, không
ghi key giả vào User Secrets thật.
- Đã xác nhận key local và gọi NVIDIA thật HTTP 200, giá mẫu đúng JSON trong
khoảng 1,26 giây. Sau khi sửa prompt tránh từ chối quá mức, smoke API có đăng nhập
trả được hai câu FAQ có nguồn (1,48 và 0,98 giây) và từ chối hai câu thiếu chính sách.
Readiness Healthy/NVIDIA ModelAccessible. Đây chưa phải benchmark 32 câu cloud;
test unit dùng HttpMessageHandler giả lập được phân biệt với smoke live.
- Model có thể trả supported=false kèm giải thích/citation: client chuẩn hóa về
answer/citations rỗng, không biến citation của câu từ chối thành chứng cứ trả lời.

Tài liệu: [NVIDIA model và mẫu endpoint](https://build.nvidia.com/nvidia/nemotron-3.5-lightning-30b-a3b),
[.NET User Secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets).


### Hậu kiểm nhiều nguồn

Với câu giá/phí, chấp nhận nguyên văn một child chunk hoặc chuỗi đầy đủ các
child chunk đã dẫn, theo thứ tự citation và không lặp nguồn. Điều này cho phép
câu “cọc” giữ cả phần đặt cọc lẫn hoàn cọc. Nội dung chèn thêm, cắt điều kiện,
đổi số/đơn vị hoặc citation ngoài retrieval vẫn bị bác. Các điều kiện khác của
controller và scope vẫn áp dụng.
