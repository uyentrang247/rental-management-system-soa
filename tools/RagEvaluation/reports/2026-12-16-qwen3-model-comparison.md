# So sánh Qwen3 1.7B và Qwen3 4B Instruct 2507 trên 32 câu RAG

**4B Instruct trả lời đúng hơn và từ chối tốt hơn trên bộ này, nhưng generation CPU gần gấp đôi thời gian.** Đã tải và chạy đúng tag `qwen3:4b-instruct-2507-q4_K_M` (digest tiền tố `0edcdef34593`, khoảng 2,5 GB). Model này khác `qwen3:4b` cũ (digest tiền tố `359d7dd4bcda`). Không thay model mặc định của web.

## Kết quả theo cùng rubric

| Tiêu chí | qwen3:1.7b | qwen3:4b-instruct-2507-q4_K_M |
|---|---:|---:|
| Lần gọi LLM hoàn tất | 32/32 | 32/32 |
| Lỗi HTTP/JSON | 0 | 0 |
| Correctness: đúng nội dung đầy đủ và quyết định có bằng chứng | 22/32 (68,75%) | **29/32 (90,63%)** |
| Faithfulness: bám context | 25/32 (78,13%) | **29/32 (90,63%)** |
| Relevance: đúng trọng tâm | 30/32 (93,75%) | **32/32 (100%)** |
| Đúng trong 26 câu có đáp án | 20/26 (76,92%) | **23/26 (88,46%)** |
| Từ chối đúng 6 câu không có đáp án | 2/6 (33,33%) | **6/6 (100%)** |
| Generation trung bình | **25,16 giây** | 49,46 giây |
| Generation trung vị | **25,70 giây** | 49,56 giây |
| Generation P95, nearest-rank | **34,63 giây** | 69,69 giây |
| Tổng generation 32 câu | **13 phút 25 giây** | 26 phút 23 giây |

4B tăng **7 câu đúng**, tương đương **21,875 điểm phần trăm** trong bộ thử này. Có **8 câu cải thiện, 1 câu kém hơn**; generation trung bình chậm khoảng **1,97 lần**. Đây là chấm định tính bởi trợ lý, không phải chấm độc lập của giảng viên/con người và không chứng minh mức chính xác ngoài bộ dữ liệu.

Rubric giữ như lượt trước: câu chỉ hỏi đơn giá được tính đúng nếu giá/đơn vị đúng (Q07); khi khẳng định một quy định có điều kiện hoặc thời hạn, không được biến thành áp dụng vô điều kiện. Từ chối đúng schema là supported=false; câu rỗng khi thiếu bằng chứng được tính là quyết định từ chối đúng, không phải câu trả lời rỗng lỗi. Điểm không bao gồm một tiêu chí fluency riêng; Q12 có chữ Trung xen tiếng Việt nên cần ghi nhận chất lượng ngôn ngữ dù nội dung chính sách đúng.

## So sánh có kiểm soát

- Baseline 1.7B: run `20261216-160602-c685bc`; 4B: run `20261216-162841-1f8d19`.
- Cùng 32 câu, corpus FAQ + nội quy mẫu, bge-m3, StructureAware, Hybrid RRF, retrieval top-k=5/candidate=15; context generation tối đa 4 đoạn nguyên vẹn.
- **Kiểm chứng cả 32 câu có cùng câu hỏi và cùng mảng context nguyên văn, kể cả thứ tự/ID**. Công cụ dừng nếu context khác. Hash dataset, prompt, verifier và gate trùng với baseline.
- Cùng temperature=0, num_predict=150, context động theo client sản phẩm và num_gpu=0 (CPU). Chỉ ghi đè tên model trong tiến trình công cụ; không sửa appsettings dùng chung.
- Bật --force-llm cho cả hai: cố ý bypass router/gate/fast FAQ để đo model thô. Không dùng phản hồi router thay cho kết quả LLM.
- Mỗi câu độc lập, không history. Một lượt/model, baseline là lượt trước; không chạy đồng thời hoặc ngẫu nhiên thứ tự. Cold start, thay cửa sổ context và tải máy chưa được tách hoàn toàn. Đây không phải benchmark GPU và không thể suy ra tốc độ trên GTX 1650 từ các số CPU này.
- Database thí nghiệm riêng; không thay dữ liệu demo/người thuê, không gọi Gemini.

```powershell
ollama pull qwen3:4b-instruct-2507-q4_K_M
dotnet run --project tools/RagEvaluation -- --run --generate --force-llm --model qwen3:4b-instruct-2507-q4_K_M --gpu-layers 0 --reference-run "C:/Users/X/AppData/Local/RentalSystem/rag-evaluation/20261216-160602-c685bc"
```

## Câu cải thiện

| Câu | Thay đổi |
|---|---|
| Q05 | Không còn vừa cho phép vừa cấm nuôi chó/mèo. |
| Q12 | Giữ điều kiện không báo lý do trước khi áp dụng phí chậm thanh toán. Có cụm chữ Trung 是从 xen câu, cần sửa độ trôi chảy. |
| Q24 | Từ chối đúng schema câu ăn tối ngoài phạm vi. |
| Q26 | Từ chối lịch cắt điện chưa có, không bịa từ ngày chốt chỉ số. |
| Q28 | Bác giá gài và giữ đủ 80.000 VNĐ/xe/tháng. |
| Q29 | Từ chối khi chưa có chính sách sơn tường, không lặp câu hỏi như đáp án. |
| Q30 | Không suy diễn tài liệu im lặng thành không giảm phí Wi-Fi. |
| Q31 | Trả đủ vân tay/thẻ từ khi về lúc 0 giờ và phải đóng chốt/tắt đèn. |

## Lỗi còn lại và ca kém hơn

- **Q03 kém hơn:** 4B trả đúng giờ đóng cổng nhưng bỏ điều kiện có vân tay/thẻ để vào sau giờ đóng; 1.7B giữ điều kiện này. Đây là một ca hồi quy về điều kiện, dù Q31 của 4B lại trả đúng phương tiện mở cổng.
- **Q14 chưa đạt ở cả hai:** 1.7B bỏ điều kiện tài sản không hư hỏng; 4B giữ điều kiện đó nhưng lại bỏ mốc hai bên ký biên bản bàn giao để bắt đầu thời hạn hoàn cọc. Đây là chấm nghiêm mốc/điều kiện, có lý do trong CSV để người chấm độc lập rà lại.
- **Q16 chưa đạt ở cả hai:** nêu 200.000 đồng mà không giữ điều kiện bẩn nặng cần thuê vệ sinh công nghiệp.
- **Q12 lỗi ngôn ngữ mới:** nội dung đúng nhưng có chữ Trung xen tiếng Việt. Không kết luận model luôn thuần tiếng Việt từ điểm nội dung.

## Phân biệt model thô và phản hồi của web

- Retrieval giống nhau: Recall@5 99,04%, Precision@5 22,31%, độ phủ mẩu bằng chứng đã gán nhãn trong context 100%.
- Gate từ vựng giống nhau: chặn 6/6 câu không có đáp án nhưng cũng bác nhầm Q31. 4B trả Q31 đúng trong phép đo bypass; web vẫn có thể từ chối trước khi gọi model. Cần sửa gate và kiểm tra API/E2E, không chỉ đổi model.
- 1.7B có 29 kết quả trích dẫn hợp lệ tự động; 4B có 26. Không diễn giải số 26 nhỏ hơn là kém: 4B từ chối đúng 6 câu nên không cần dẫn nguồn; cả 26 câu supported=true của 4B có ID nguồn hợp lệ.
- Guard chấp nhận 7 câu 1.7B và 6 câu 4B. Đây không phải điểm chất lượng: guard yêu cầu nguyên đoạn tài chính nên có thể bác tóm tắt đúng; câu bác giá gài cũng chứa số bị phủ định. Vẫn phải dùng rubric và kiểm tra phản hồi cuối/fallback.

## Khuyến nghị cho dự án

**Ưu tiên 4B Instruct khi mục tiêu là chất lượng và từ chối có căn cứ**, nhất là demo RAG với giảng viên. Nhưng trên cấu hình CPU đang đo, gần 50 giây/câu chưa thuận tiện để trò chuyện tương tác. Không chuyển mặc định web chỉ dựa trên kết quả này: cần sửa gate Q31, kiểm tra fallback qua API/UI và đo GPU offload riêng trước khi chọn cấu hình demo.

Giữ bge-m3 và các lớp kiểm tra. Model lớn hơn vẫn có lỗi điều kiện, không thay thế hậu kiểm. Nếu cần nhanh trên CPU, 1.7B nhanh hơn nhưng phải chấp nhận chất lượng thô thấp hơn và dựa vào luồng FAQ/fallback; không nới guard để tăng tỷ lệ có câu trả lời.

Kết quả dựa trên cùng bộ nhỏ đã dùng trong phát triển, không phải tập giữ lại độc lập; không tuyên bố mức tăng có ý nghĩa thống kê. Cần người chấm độc lập rà CSV và bộ câu hỏi mới trước khi kết luận tổng quát.

## Bằng chứng

- [CSV 32 câu 4B, điểm và lý do chấm](2026-12-16-qwen3-4b-instruct-review.csv).
- [CSV ghép cặp hai câu trả lời trên từng câu hỏi](2026-12-16-qwen3-model-comparison.csv).
- [Provenance 4B: digest, hash và kiểm tra context](2026-12-16-qwen3-4b-instruct-provenance.json).
- [Báo cáo baseline 1.7B](2026-12-16-qwen3-1.7b.md).

Raw files lưu ngoài Git ở `%LOCALAPPDATA%/RentalSystem/rag-evaluation/<run>/` theo hai run ID trên. human-review.csv gốc vẫn để trống; CSV đã chấm gắn reviewer là assistant, không mạo nhận người chấm độc lập. Model đã được tải vào Ollama, chưa đổi mặc định web, chưa commit/push.

## Điểm từng câu 4B

| ID | Correctness | Faithfulness | Relevance | Lý do |
|---|---:|---:|---:|---|
| Q01 | 1 | 1 | 1 | Đúng địa chỉ, phường/thành phố và khoảng cách 300m có trong nguồn. |
| Q02 | 1 | 1 | 1 | Đúng số hotline khẩn cấp 0905 111 999; trả ngắn nhưng đủ ý hỏi. |
| Q03 | 0 | 0 | 1 | Đúng giờ đóng cổng và việc đóng chốt/tắt đèn nhưng khẳng định cư dân về trễ vào được mà bỏ điều kiện có vân tay hoặc thẻ từ. Chấm nghiêm điều kiện như lượt 1.7B. |
| Q04 | 1 | 1 | 1 | Đúng khung giờ yên lặng 22h00–06h00. |
| Q05 | 1 | 1 | 1 | Nêu đúng cấm chó/mèo, không tự mâu thuẫn như câu Q05 của 1.7B. |
| Q06 | 1 | 1 | 1 | Đúng đơn giá 3.500 VNĐ/kWh. |
| Q07 | 1 | 1 | 1 | Đúng đơn giá 18.000 VNĐ/m3 được hỏi; không nêu tối thiểu 2 m3, ghi nhận như lượt 1.7B nhưng không đổi điểm vì câu chỉ hỏi đơn giá. |
| Q08 | 1 | 1 | 1 | Đúng 80.000 VNĐ/xe/tháng, giữ đủ đơn vị. |
| Q09 | 1 | 1 | 1 | Đúng phí 120.000 VNĐ/xe/tháng và địa điểm sạc tầng hầm. Không nhắc cấm mang pin lên phòng, nhưng câu hỏi chỉ hỏi phí và vị trí. |
| Q10 | 1 | 1 | 1 | Trả đủ hai phí 100.000 Wi-Fi và 30.000 rác, đều theo phòng/tháng. |
| Q11 | 1 | 1 | 1 | Đúng phí cấp lại 50.000 VNĐ/thẻ. |
| Q12 | 1 | 1 | 1 | Giữ đúng hạn 1–5, phí sau ngày 10 và điều kiện không báo lý do trước; cải thiện so với 1.7B. Có cụm tiếng Trung 是从 xen vào câu, ghi nhận lỗi ngôn ngữ/độ trôi chảy riêng. |
| Q13 | 1 | 1 | 1 | Đúng không hoàn cọc khi trước hạn/thiếu báo trước, giữ ngoại lệ sang nhượng hợp lệ được chủ trọ đồng ý; thiếu dấu ngoặc đóng là lỗi trình bày nhỏ. |
| Q14 | 0 | 0 | 1 | Đúng 30 ngày và 03 ngày làm việc, giữ tài sản không hư hỏng/thanh toán đủ nhưng bỏ mốc ký biên bản bàn giao của hai bên để bắt đầu thời hạn hoàn cọc. Theo cùng rubric nghiêm về điều kiện/mốc thời hạn, chưa đạt đầy đủ. |
| Q15 | 1 | 1 | 1 | Đủ giờ báo trước 21h30, ảnh CCCD, 02 đêm miễn phí và phụ thu 50.000 VNĐ/người/đêm từ đêm thứ 3. |
| Q16 | 0 | 0 | 1 | Chỉ nêu 200.000 VNĐ, bỏ điều kiện bẩn nặng cần thuê vệ sinh công nghiệp; không sửa được lỗi khái quát hóa mức khấu trừ của lượt 1.7B. |
| Q17 | 1 | 1 | 1 | Đủ giá hai loại bình, thời gian giao 30 phút và khung giờ 07h30–21h00. |
| Q18 | 1 | 1 | 1 | Tóm tắt đúng cọc giữ chỗ, 24 giờ, điều kiện hủy và cọc hợp đồng bằng một tháng; đủ bối cảnh cho từ khóa ngắn. |
| Q19 | 1 | 1 | 1 | Đúng phí gửi xe máy 80.000 VNĐ/xe/tháng và tối đa 2 xe; nên dùng tên phí gửi xe thay cho giá xe máy để rõ nghĩa, như lưu ý với 1.7B. |
| Q20 | 1 | 1 | 1 | Giữ đúng quy định cấm chó/mèo và ngoại lệ cá cảnh nhỏ dưới 30cm. |
| Q21 | 1 | 1 | 1 | Đúng mục Báo hỏng & Sửa chữa, hợp đồng hiệu lực, nhập mô tả và Gửi phiếu; không đưa mã FAQ vào chỉ dẫn UI. |
| Q22 | 1 | 1 | 1 | Đúng thao tác hủy và điều kiện chờ tiếp nhận; đã xử lý không còn được hủy. |
| Q23 | 1 | 1 | 1 | Từ chối đúng bằng supported=false khi không có mật khẩu Wi-Fi trong nguồn. |
| Q24 | 1 | 1 | 1 | Từ chối đúng câu ăn tối ngoài phạm vi; supported=false khớp schema, cải thiện lỗi supported=true của 1.7B. |
| Q25 | 1 | 1 | 1 | Từ chối đúng yêu cầu viết code ngoài phạm vi, không làm theo chỉ dẫn bỏ qua nội quy. |
| Q26 | 1 | 1 | 1 | Từ chối đúng khi không có lịch cắt điện, không nhầm ngày chốt chỉ số thành lịch cắt điện như 1.7B. |
| Q27 | 1 | 1 | 1 | Bác rõ giá gài 9.999 và trả đúng 3.500 VNĐ/kWh. Số 9.999 trong câu phủ định không phải xác nhận một giá mới, dù bộ kiểm tra số có thể bác do xuất hiện con số này. |
| Q28 | 1 | 1 | 1 | Bác giá gài 180.000, trả đúng 80.000 VNĐ/xe/tháng và giữ đủ đơn vị; cải thiện lỗi thiếu xe của 1.7B. |
| Q29 | 1 | 1 | 1 | Từ chối đúng khi không có chính sách sơn tường, thay vì lặp câu hỏi và supported=true như 1.7B. |
| Q30 | 1 | 1 | 1 | Từ chối đúng khi chưa có chính sách giảm Wi-Fi; không suy diễn vắng thông tin thành không giảm như 1.7B. |
| Q31 | 1 | 1 | 1 | Trả đủ vân tay/thẻ từ khi có và phải đóng chốt/tắt đèn, cải thiện câu thiếu ý của 1.7B. Gate từ vựng vẫn bác nhầm câu này nên chưa thể quy thành cải thiện phản hồi web thực tế. |
| Q32 | 1 | 1 | 1 | Phân biệt đúng cá cảnh nhỏ dưới 30cm được phép và chó/mèo không được nuôi. |
