# Kết quả kiểm tra ngày 16/12/2026

Phạm vi: sửa context và thiết lập đánh giá theo bài giảng; không thay provider/model dùng chung, không nới hậu kiểm, không sửa dữ liệu web.

## Kiểm thử tự động

- Trước khi sửa: 4 test lỗi đúng các nguyên nhân cắt child ở 700/1.100 ký tự, thiếu đoạn hạng 3-4, parent không chứa child.
- Sau sửa: `dotnet test tests/rag-service.tests --no-restore --verbosity minimal`: 148/148 đạt.
- `python tools/RagEvaluation/test_score_review.py`: 3 test đạt, bao gồm điểm trống, mẫu số đã chấm, nhãn không hợp lệ và dòng trùng.
- `dotnet build tools/RagEvaluation --no-restore --verbosity minimal`: đạt, 0 warning/error.

## Retrieval dùng model thật

Lượt `20261216-135819-e85ccb`, bge-m3, corpus FAQ + nội quy mẫu, 32 câu (26 có đáp án, 6 không có đáp án). Query embedding làm nóng trước cho tất cả cấu hình. Top-k 5; context gửi tối đa 4 đoạn. Không chạy generation trong phép so sánh này.

| Cấu hình | Recall@5 | Precision@5 | MRR@5 | nDCG@5 | Phủ mẩu bằng chứng trong context |
|---|---:|---:|---:|---:|---:|
| StructureAware + Hybrid | 0.9904 | 0.2231 | 1.0000 | 0.9878 | 1.0000 |
| FixedSize + Hybrid | 0.9904 | 0.2308 | 0.9808 | 0.9793 | 1.0000 |
| Recursive + Hybrid | 0.9936 | 0.4000 | 1.0000 | 1.0000 | 1.0000 |
| StructureAware + BM25 | 0.9904 | 0.2231 | 1.0000 | 0.9867 | 1.0000 |
| StructureAware + Dense | 0.9808 | 0.2154 | 0.9808 | 0.9718 | 1.0000 |

Độ phủ chỉ đo các mẩu bằng chứng đã gán nhãn, không chứng minh mọi thông tin của câu trả lời đều đúng. Precision còn thấp: thường chỉ 1 đoạn liên quan trong top-5. Cả 6 câu không có đáp án đều vẫn có kết quả retrieval thô; router chặn 4/6. Hai câu thiếu chính sách trong đúng chủ đề vượt router, cần xử lý ở tầng quyết định có đủ bằng chứng.

Không kết luận Recursive tốt nhất nói chung từ corpus nhỏ này. Nhãn chuỗi có thiên lệch; cần mở rộng dữ liệu, kiểm tra nhãn và có tập giữ lại riêng trước khi chọn cấu hình.

## Generation kiểm tra trên 7 câu

Lượt `20261216-135907-c35ffd`, qwen3:1.7b trực tiếp qua Ollama, các câu Q05,Q09,Q15,Q20,Q28,Q29,Q30. Đây là tập con tập trung vào lỗi cũ và thiếu chính sách; chưa phải chấm toàn bộ 32 câu.

- 7/7 lần gọi hoàn tất; không lỗi JSON/HTTP. Thời gian trung bình khoảng 19,56 giây, có thể gồm chi phí tải model/đổi context.
- 7/7 câu có ID trích dẫn thuộc context. Điều này **không chứng minh nội dung đúng**.
- Q05/Q20 trả được quy định thú cưng. Q09 nêu đúng phí sạc 120.000 VNĐ/xe/tháng và vị trí sạc. Q15 nêu được giờ báo trước và phụ thu từ đêm thứ 3.
- Q28 vẫn đổi đơn vị 80.000 VNĐ/**xe**/tháng thành 80.000 VNĐ/**phòng**/tháng, dù context giữ đủ đơn vị. Hậu kiểm bác câu này.
- Q29 hỏi được sơn tường hay không: model đánh dấu supported=true nhưng chỉ lặp câu hỏi và nguồn. Q30 hỏi giảm Wi-Fi cho khách lâu năm: model tự kết luận không giảm, dù tài liệu chưa quy định. Cả hai bị hậu kiểm bác.
- Chỉ 2/7 câu được guard chấp nhận. Guard yêu cầu nguyên đoạn cho giá/phí nên có thể bác cả tóm tắt đúng; không dùng tỷ lệ này làm accuracy.

Các quan sát trên là rà soát kỹ thuật. CSV vẫn để trống điểm correctness/faithfulness/relevance để người chấm độc lập đánh giá. Không ghi điểm chưa chấm thành 0 hoặc công bố chatbot đã đạt 100%.

## Phần tiếp theo được bằng chứng gợi ý

1. Đánh giá và cải thiện quyết định thiếu bằng chứng cho câu hỏi trong đúng chủ đề nhưng tài liệu chưa có chính sách.
2. Giảm đoạn nhiễu và thử reranking có kiểm soát, đo lại Precision/Recall và latency.
3. Chấm toàn bộ câu trả lời bằng rubric trong README; bổ sung tập giữ lại, câu nhiều điều kiện và diễn đạt mới.

Kết quả chi tiết nằm ngoài Git tại `%LOCALAPPDATA%/RentalSystem/rag-evaluation/<run>/`. Các thay đổi bổ sung sau lượt đo chỉ tăng kiểm tra parent cũ và metadata/bảo vệ tham số của công cụ; corpus, model mặc định và prompt sinh câu trả lời của lượt đo giữ nguyên.


## Bổ sung: chặn thiếu bằng chứng và giữ đơn vị/điều kiện

- Test tái hiện câu nuôi thỏ được model cho phép dù nguồn chỉ nói chó/mèo đã thất bại trước sửa.
- Sau sửa: 166/166 test RAG đạt. Hai câu sơn tường và giảm Wi-Fi được kiểm tra trên corpus mẫu thật: retrieval có kết quả nhưng controller từ chối trước khi gọi generator. Các test API xác nhận Sources rỗng, Grounded=false và lịch sử giữ câu từ chối.
- Kiểm tra sai đơn vị/miễn phí trả đúng nguyên đoạn phí gửi xe, gồm 80.000 VNĐ/xe/tháng, giới hạn số xe và ngoại lệ xe đạp. Verifier bác các ca đổi m3 thành người/tháng, bỏ giới hạn miễn phí hoặc điều kiện hoàn cọc; câu quyền cho phép/cấm cũng không được đảo hoặc bỏ điều kiện.
- Lượt raw generation `20261216-160243-b78232` (Q28,Q29,Q30), qwen3:1.7b: 3 lần gọi hoàn tất, trung bình khoảng 24 giây. Prompt mới chưa đủ chữa lỗi model: hai câu thiếu chính sách vẫn có supported=true; một câu phí thiếu đơn vị xe bị guard bác. Công cụ cố ý bypass gate để quan sát model thô; đây không phải kết quả controller web. Controller đã có gate từ vựng độc lập và test từ chối trước generation.
- Gate từ vựng có thể từ chối nhầm câu đồng nghĩa hoặc bỏ sót suy diễn chưa có test; chưa tuyên bố kiểm tra entailment tổng quát hay độ chính xác 100%. Không nới quy tắc hậu kiểm tài chính.


## Đã chạy đủ 32 câu qua LLM

Xem [báo cáo đầy đủ 32 câu, ngày 16/12/2026](reports/2026-12-16-qwen3-1.7b.md).
Run `20261216-160602-c685bc` dùng `--generate --force-llm`: 32 lần gọi hoàn tất,
không lỗi; chấm định tính bởi trợ lý: correctness 22/32, faithfulness 25/32,
relevance 30/32. Trung bình generation 25,16 giây. Đây là model thô bỏ router/gate,
không phải tỷ lệ trả lời cuối của web. Phát hiện thêm gate bác nhầm Q31. CSV và
provenance được lưu trong reports; vẫn cần người chấm độc lập và phép đo API/E2E.


## So sánh thêm Qwen3 4B Instruct 2507

Đã tải `qwen3:4b-instruct-2507-q4_K_M` và chạy đủ 32 câu (run
`20261216-162841-1f8d19`), 0 lỗi, cùng context nguyên văn từng câu với baseline
1.7B. Theo cùng rubric của trợ lý: đúng 29/32 so với 22/32; từ chối đúng 6/6
so với 2/6. Generation CPU trung bình 49,46 so với 25,16 giây. Chưa đổi mặc
định web. [Báo cáo ghép cặp và giới hạn](reports/2026-12-16-qwen3-model-comparison.md).


## Đã chuyển web sang 4B Instruct và thử GPU

Ngày 17/12: Provider Ollama, model 4B Instruct, GPU24, timeout120. Ba câu khớp
context: CPU trung bình 57,30 giây; GPU lượt sau 20,32 giây, nhanh 2,82 lần;
lượt đầu có tải model gần 90 giây. API thật trả 200 sau 14,22 giây với nguồn
FAQ-06 qua HybridRrf và fallback nguồn. 170 test RAG đạt.
[Báo cáo chi tiết GPU và giới hạn](reports/2026-12-17-qwen3-gpu.md).


## Đã chạy đủ 32 câu NVIDIA và so sánh Qwen 4B

Run NVIDIA `20261217-053542-265f65`, 32/32 context khớp Qwen, không lỗi và
không fallback inference: correctness 28/32, faithfulness 29/32, relevance31/32;
trung bình 1,13 giây. Qwen CPU 32 câu đúng29/32, trung bình49,46 giây. Trên ba
câu có GPU baseline tương ứng: NVIDIA1,24 giây so với GPU20,32 giây. Prompt và
output cap khác nhau theo provider; chưa có chấm độc lập. Xem
[báo cáo cùng rubric và các giới hạn](reports/2026-12-17-nvidia-vs-qwen4b.md).


## Hồi quy NVIDIA sau sửa ngày/đơn vị/giá gài

32 + 11 câu đã chạy, không lỗi API, 193 test đạt. Bốn lỗi mục tiêu Q12/Q16/Q27/Q28
đã sửa trong lượt chạy đầy đủ; còn sai diễn đạt và giao thức từ chối ở bộ bổ sung.
Thinking tăng trung bình từ 1,13 lên 6,61 giây. Xem
[bằng chứng và giới hạn](reports/2026-12-17-nvidia-financial-fixes.md).


## Sửa diễn đạt và giao thức từ chối bằng trích đoạn

196 test đạt. Hai run mới 32 + 11 câu, không lỗi API; 8/8 negative từ chối,
35/35 positive chọn bằng chứng. 34/35 positive qua strict verifier; câu hỏi ngắn
“cọc” còn dẫn nhiều đoạn nên cần fallback. Đây là đầu ra adapter trích nguồn,
không phải lời văn thô NVIDIA. Xem [báo cáo và giới hạn](reports/2026-12-17-nvidia-extractive-regressions.md).


## Câu cọc nhiều nguồn

Đã sửa hậu kiểm chuỗi nguyên văn nhiều nguồn. 201 test đạt; Q18 gọi NVIDIA thật
với 2 nguồn qua guard, không cần fallback. Xem [báo cáo riêng](reports/2026-12-17-deposit-multi-source.md).
