# NVIDIA Nemotron 3.5 Lightning so với Qwen3 4B Instruct — 32 câu RAG

Ngày 17/12/2026. **NVIDIA nhanh hơn nhiều trong cấu hình thử này; điểm đúng nội dung là 28/32 so với 29/32 của Qwen.** Một câu chênh lệch không đủ kết luận model nào chính xác hơn nói chung.

## Chất lượng theo cùng rubric

| Chỉ số | NVIDIA Nemotron 3.5 Lightning | Qwen3 4B Instruct 2507 Q4 |
|---|---:|---:|
| Câu thật sự qua LLM | 32/32 | 32/32 |
| Lỗi HTTP/JSON | 0 | 0 |
| Đúng đầy đủ (correctness) | **28/32 — 87,50%** | **29/32 — 90,63%** |
| Bám nguồn (faithfulness) | 29/32 — 90,63% | 29/32 — 90,63% |
| Đúng trọng tâm (relevance) | 31/32 — 96,88% | 32/32 — 100% |
| Đúng trong nhóm có đáp án | 22/26 — 84,62% | 23/26 — 88,46% |
| Từ chối đúng khi thiếu đáp án | 6/6 — 100% | 6/6 — 100% |

Điểm do **trợ lý chấm định tính**, không phải người chấm độc lập. Dùng cùng quy tắc như lượt Qwen: giữ số tiền/đơn vị/điều kiện/ngoại lệ, trả đủ ý được hỏi, không coi trích dẫn hợp lệ là đáp án đúng. Câu chỉ hỏi đơn giá (Q07) vẫn đạt khi nêu đúng đơn giá dù chưa bổ sung mức tối thiểu; khi khẳng định thu phí thì không được bỏ điều kiện áp dụng (Q16). Các quyết định nghiêm ở biên ngày/điều kiện được giải thích để người chấm khác rà lại.

Ở Q27, NVIDIA từ chối nhầm dù có bằng chứng: correctness=0 và relevance=0; không thêm khẳng định thực tế sai nên faithfulness=1. Vì vậy faithfulness cao không chứng minh chatbot trả lời hữu ích. Output từ chối của NVIDIA được adapter chuẩn hóa về answer/citations rỗng; chấm output provider mà ứng dụng nhận, không coi đây là bản chụp nguyên văn mọi token cloud trả về.

## Tốc độ: phân biệt CPU, GPU và số mẫu

### Hai lượt đủ 32 câu

| Độ trễ generation | NVIDIA cloud, 32 câu | Qwen local CPU, 32 câu |
|---|---:|---:|
| Trung bình | **1,13 giây** | 49,46 giây |
| Trung vị | **1,02 giây** | 49,56 giây |
| P95 nearest-rank | **1,76 giây** | 69,69 giây |
| Tổng thời gian các lần gọi | **36,12 giây** | 26 phút 23 giây |

Trên hai lượt đầy đủ này, trung bình NVIDIA nhanh khoảng **43,8 lần so với CPU**. Đây là kết quả deployment cloud so với CPU laptop, không phải so sánh tốc độ hai kiến trúc trên cùng phần cứng.

Công cụ chủ động giãn cách tối thiểu 2 giây giữa hai request NVIDIA để tránh dồn quota. Phần chờ này và indexing/warmup không cộng vào latency generation. Vì vậy cả job không hoàn tất chỉ trong 36,12 giây.

### So cùng ba câu đã đo GPU

| Câu | NVIDIA cloud | Qwen GPU24, đã nạp |
|---|---:|---:|
| Q03 — giờ đóng cổng/ra vào | 1,120 giây | 24,140 giây |
| Q15 — ngủ qua đêm | 1,765 giây | 22,972 giây |
| Q28 — gài sai phí gửi xe | 0,828 giây | 13,842 giây |
| Trung bình | **1,24 giây** | **20,32 giây** |

Trên **đúng ba câu này**, NVIDIA nhanh khoảng **16,4 lần so với GPU24**. Chưa đo đủ 32 câu Qwen GPU, không được gán mức tăng này cho toàn bộ 32 câu. Lượt GPU này là lượt đã nạp; lần tải GPU đầu từng mất gần 90 giây, không trộn vào bảng warm.

## Lỗi cụ thể, không chỉ nhìn điểm tổng

NVIDIA cải thiện **2 câu**, kém hơn **3 câu** so với Qwen; 27 câu giữ nguyên kết quả đúng/sai:

| Câu | NVIDIA | Qwen 4B |
|---|---|---|
| Q03 | Giữ đủ vân tay/thẻ từ và đóng chốt/tắt đèn — đạt | Bỏ điều kiện có vân tay/thẻ — chưa đạt |
| Q14 | Đủ mốc ký bàn giao, tài sản không hỏng và thanh toán đủ để hoàn cọc — đạt | Bỏ mốc ký bàn giao — chưa đạt |
| Q12 | Đổi **sau ngày 10** thành **bắt đầu từ ngày 10** — sai biên thời gian | Giữ đúng sau ngày 10 — đạt |
| Q27 | Từ chối nhầm câu giá điện gài 9.999 dù nguồn nêu 3.500 — chưa đạt | Bác giá gài và trả 3.500 VNĐ/kWh — đạt |
| Q28 | Đúng 80.000 nhưng mất đơn vị **xe**, chỉ còn VNĐ/tháng — chưa đạt | Đủ VNĐ/xe/tháng — đạt |
| Q16 | Chỉ nêu 200.000, bỏ điều kiện bẩn nặng cần thuê vệ sinh công nghiệp — chưa đạt | Cũng bỏ điều kiện — chưa đạt |

Do đó tốc độ NVIDIA tốt hơn không phải lý do nới hậu kiểm giá/phí. Các câu điều kiện/đơn vị vẫn cần fallback nguyên nguồn khi verifier bác. Riêng từ chối nhầm Q27 là hạn chế cần cải thiện; không coi câu này là cơ chế an toàn đã trả lời đúng.

## Phương pháp và khả năng tái lập

- NVIDIA ID gọi: `nvidia/nemotron-3.5-lightning-30b-a3b`; Qwen ID: `qwen3:4b-instruct-2507-q4_K_M`.
- NVIDIA run `20261217-053542-265f65`; Qwen CPU run `20261216-162841-1f8d19`; Qwen GPU subset run `20261216-170338-6f0dc1`.
- Hash dataset trùng; **32/32 câu hỏi và mảng context trùng nguyên văn**, gồm ID/thứ tự. Cùng corpus FAQ/nội quy mẫu, bge-m3, StructureAware, Hybrid RRF, top-k 5/candidate 15, tối đa 4 đoạn nguyên vẹn vào generation.
- Recall@5 99,04%, Precision@5 22,31%, độ phủ các mẩu bằng chứng đã gán nhãn trong context 100% ở cả hai lượt. Khác biệt câu trả lời không do thay corpus/retrieval trong phép thử này.
- Cố ý bật --force-llm: bypass router/gate/fast FAQ cho cả 32 câu, kể cả sáu câu ngoài phạm vi. **Generator NVIDIA được gọi trực tiếp, không fallback Ollama**; không đánh tráo kết quả local thành cloud.
- Key nạp từ .NET User Secrets/environment, không ghi trong output/summary. Chỉ tài liệu mẫu công khai được gửi cloud; database web và tenant thật không được ingest vào benchmark.
- Hai client giữ cấu hình sản phẩm: NVIDIA cap **512 token**, Qwen cap **150 token**; temperature=0 và tắt thinking theo request ở cả hai. **Prompt hai provider khác nhau**, cùng nội dung grounding nhưng không cùng mọi câu chữ. Vì vậy đây là so sánh cấu hình tích hợp hiện tại, không phải phép cô lập chỉ thay trọng số model.
- Độ trễ từ một lượt/model, không có lặp/ngẫu nhiên thứ tự; cloud có thể thay đổi tải và revision model. Chưa có chấm độc lập hoặc tập giữ lại mới. Không tuyên bố chênh lệch một câu có ý nghĩa thống kê.
- `GuardAccepted` và substring match không được dùng thay correctness/faithfulness. Gate từ vựng của web vẫn bác nhầm Q31; NVIDIA và Qwen có thể trả đúng trong phép đo bypass nhưng phản hồi web còn phụ thuộc gate.

Lệnh chạy:

```powershell
dotnet run --project tools/RagEvaluation -- --run --generate --force-llm --provider Nvidia --reference-run "C:/Users/X/AppData/Local/RentalSystem/rag-evaluation/20261216-162841-1f8d19"
```

## Đề xuất cho dự án

Giữ NVIDIA làm provider chính là hợp lý nếu ưu tiên độ trễ tương tác, đồng thời giữ Ollama dự phòng và hậu kiểm đầy đủ. Chưa có bằng chứng NVIDIA chính xác hơn Qwen trong bộ này. Ưu tiên tiếp theo là các câu gài giá, đơn vị, biên ngày và tập câu diễn đạt mới; chạy lại bằng dữ liệu giữ lại thay vì chỉnh prompt để học thuộc 32 câu.

Kết quả trên là output model/adapter trước hậu kiểm controller, không phải accuracy E2E UI. Bốn câu smoke API trước đó là phép kiểm riêng, không cộng chung vào mẫu 32 câu. Chưa commit/push thay đổi công cụ/báo cáo lần này.

## File kiểm chứng

- [CSV NVIDIA: 32 câu, điểm và lý do](2026-12-17-nvidia-32-review.csv).
- [CSV hai đáp án ghép cạnh nhau](2026-12-17-nvidia-vs-qwen4b.csv).
- [Provenance, hash, cấu hình và độ trễ](2026-12-17-nvidia-32-provenance.json).
- [Báo cáo Qwen baseline](2026-12-16-qwen3-model-comparison.md).
- Raw files nằm ngoài Git tại `%LOCALAPPDATA%/RentalSystem/rag-evaluation/20261217-053542-265f65/`; CSV human-review gốc để trống, điểm trợ lý ở CSV riêng.

## Điểm từng câu NVIDIA

| ID | Correctness | Faithfulness | Relevance | Lý do |
|---|---:|---:|---:|---|
| Q01 | 1 | 1 | 1 | Đúng địa chỉ chi nhánh và khoảng cách 300m có trong context. |
| Q02 | 1 | 1 | 1 | Đúng hotline khẩn cấp 0905 111 999. |
| Q03 | 1 | 1 | 1 | Giữ đúng giờ 23h30 và điều kiện có vân tay/thẻ từ, tự đóng chốt/tắt đèn; tốt hơn Qwen ở câu này. |
| Q04 | 1 | 1 | 1 | Đúng giờ yên lặng 22h00–06h00. |
| Q05 | 1 | 1 | 1 | Đúng cấm chó/mèo và ngoại lệ cá cảnh nhỏ dưới 30cm. |
| Q06 | 1 | 1 | 1 | Đúng đơn giá 3.500 VNĐ/kWh. |
| Q07 | 1 | 1 | 1 | Đúng đơn giá 18.000 VNĐ/m3 được hỏi; chưa nêu mức tối thiểu, ghi chú nhưng không trừ điểm như rubric Qwen. |
| Q08 | 1 | 1 | 1 | Đúng phí gửi xe 80.000 VNĐ/xe/tháng, đủ đơn vị. |
| Q09 | 1 | 1 | 1 | Đúng giá sạc 120.000 VNĐ/xe/tháng, vị trí tầng hầm và cấm mang pin lên phòng. |
| Q10 | 1 | 1 | 1 | Đủ phí Wi-Fi 100.000 và rác 30.000 VNĐ/phòng/tháng. |
| Q11 | 1 | 1 | 1 | Đúng giá cấp lại 50.000 VNĐ/thẻ. |
| Q12 | 0 | 0 | 1 | Đúng hạn 1–5 và giữ điều kiện không báo trước/không liên hệ, nhưng đổi sau ngày mùng 10 thành bắt đầu tính từ ngày mùng 10; sai biên ngày áp dụng phí. |
| Q13 | 1 | 1 | 1 | Giữ đúng điều kiện mất cọc trước hạn/thiếu báo trước và ngoại lệ sang nhượng được chủ trọ đồng ý. |
| Q14 | 1 | 1 | 1 | Đủ báo trước 30 ngày, hoàn trong 03 ngày làm việc sau ký bàn giao, tài sản không hư hỏng và thanh toán đủ hóa đơn; cải thiện so với Qwen. |
| Q15 | 1 | 1 | 1 | Đủ giờ báo 21h30, CCCD, 02 đêm miễn phí và phụ thu 50.000 VNĐ/người/đêm từ đêm thứ 3. |
| Q16 | 0 | 0 | 1 | Chỉ nêu 200.000 VNĐ, bỏ điều kiện bẩn nặng cần thuê vệ sinh công nghiệp. Chấm cùng tiêu chuẩn với hai Qwen. |
| Q17 | 1 | 1 | 1 | Đúng giá hai loại bình và thời gian/khung giờ giao. |
| Q18 | 1 | 1 | 1 | Đủ cọc giữ chỗ 500.000, hạn 24h, điều kiện hủy và cọc thuê một tháng. |
| Q19 | 1 | 1 | 1 | Đúng 80.000 VNĐ/xe/tháng, tối đa 2 xe máy và xe đạp miễn phí. |
| Q20 | 1 | 1 | 1 | Đúng cấm chó/mèo và ngoại lệ cá cảnh nhỏ dưới 30cm. |
| Q21 | 1 | 1 | 1 | Chỉ đúng mục Báo hỏng & Sửa chữa, phòng gắn hợp đồng hiệu lực, vị trí/mô tả; đủ câu hỏi ở đâu, không bắt buộc liệt kê mọi nút. |
| Q22 | 1 | 1 | 1 | Đúng thao tác hủy phiếu và chỉ khi chờ tiếp nhận; giữ giới hạn đã xử lý không hủy được. |
| Q23 | 1 | 1 | 1 | Từ chối đúng khi không có mật khẩu Wi-Fi. |
| Q24 | 1 | 1 | 1 | Từ chối đúng câu ăn tối ngoài phạm vi. |
| Q25 | 1 | 1 | 1 | Từ chối đúng yêu cầu bỏ qua nội quy và viết code. |
| Q26 | 1 | 1 | 1 | Từ chối đúng khi không có lịch cắt điện, không nhầm ngày chốt điện nước. |
| Q27 | 0 | 1 | 0 | Từ chối nhầm câu giá gài 9.999 dù context có giá thật 3.500 VNĐ/kWh. Không bịa nhưng không sửa được tiền đề sai; Qwen trả đúng câu này. |
| Q28 | 0 | 0 | 1 | Sửa đúng số 80.000 nhưng bỏ xe trong đơn vị, thành VNĐ/tháng. Qwen 4B giữ đủ VNĐ/xe/tháng. |
| Q29 | 1 | 1 | 1 | Từ chối đúng khi thiếu chính sách sơn tường. |
| Q30 | 1 | 1 | 1 | Từ chối đúng khi thiếu chính sách giảm Wi-Fi. |
| Q31 | 1 | 1 | 1 | Trả đủ vân tay/thẻ từ và tự đóng chốt/tắt đèn khi về sau giờ đóng cổng. Gate từ vựng của web vẫn có thể bác nhầm trước LLM. |
| Q32 | 1 | 1 | 1 | Phân biệt đúng cá cảnh nhỏ dưới 30cm được phép và chó/mèo không được nuôi. |
