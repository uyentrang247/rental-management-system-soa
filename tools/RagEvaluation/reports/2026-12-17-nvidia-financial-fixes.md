# NVIDIA: hồi quy biên ngày, đơn vị và tiền đề sai

Đã điều chỉnh prompt và bật suy luận có ngân sách: thinking=true,
reasoning_budget=512, max_tokens=1536. Không sửa dữ liệu nội quy hoặc nới hậu kiểm.
Phân biệt supported của câu trả lời với tính đúng/sai của tiền đề câu hỏi.
Giữ nguyên đơn vị, điều kiện và quan hệ sau/trước trong nguồn.

## Bằng chứng thực chạy

- 193/193 test RAG đạt; gồm kiểm tra ngân sách cấu hình và 3 trường hợp hậu kiểm
  phải bác câu đổi biên ngày, thiếu mẫu số xe, thiếu điều kiện vệ sinh công nghiệp.
- Run 20261217-060419-f01d5c: gọi NVIDIA trực tiếp đủ 32 câu, context khớp baseline,
  0 lỗi API/schema, không fallback Ollama. Trung bình 6,61 giây/câu so với baseline
  tắt thinking 1,13 giây (khoảng 5,9 lần chậm hơn).
- Q12 giữ “sau ngày mùng 10”; Q16 giữ bẩn nặng + vệ sinh công nghiệp;
  Q27 sửa 9.999 thành 3.500 VNĐ/kWh với supported=true;
  Q28 đủ 80.000 VNĐ/xe/tháng. Sáu câu không có bằng chứng đều supported=false.
- Run 20261217-060810-617b2c: 11 cách hỏi bổ sung, 0 lỗi, trung bình 6,17 giây.
  H02 giữ sau ngày 10; H03–H08 sửa giá/đơn vị/điều kiện thay vì từ chối;
  H11 không áp dụng phí vệ sinh cho phòng chỉ hơi bụi.
- API web thật sau restart: câu vượt tồn kho trả FAQ-05, grounded=true,
  numericCheckPassed=true. Readiness Healthy, NVIDIA ModelAccessible và Ollama
  ModelAvailable. Bộ giá/phí dùng corpus thí nghiệm riêng, không phải biểu phí
  thực của tài khoản demo.

## Giới hạn phải giữ khi trình bày

Đây là review định tính của assistant, chưa có chấm độc lập; không phải bảo đảm
chất lượng cho mọi câu hỏi. Không công bố toàn bộ 43 câu đều đúng.

- Q13 và Q31 tự biến đổi tên nội quy thành tên sai dù nội dung chính có căn cứ.
- H01 có phần ngoặc diễn đạt hạn ngày 5 chưa chính xác; H05 gọi mức tối thiểu
  tính phí 2m³ là yêu cầu sử dụng tối thiểu, cần tránh khi diễn giải.
- H09 nói nguồn không nêu ưu đãi sinh viên nhưng vẫn supported=true, lệch giao
  thức từ chối (1/2 negative của bộ bổ sung). Hậu kiểm hiện bác câu này;
  không được tính là từ chối đúng ở mức generator.
- Chỉ 5/32 và 0/11 câu được strict verifier chấp nhận trực tiếp; phần lớn câu
  tài chính cần fallback trích nguyên đoạn nguồn. Các số liệu ở trên là output
  model thô, không phải kết quả cuối của controller cho toàn bộ 43 câu.
- Hai thử nghiệm chỉ chỉnh prompt/tắt thinking chưa đủ: còn thiếu đơn vị hoặc
  từ chối nhầm; đổi thứ tự schema còn suy diễn chính sách sơn tường. Không giữ
  cấu hình đó. Thinking có cải thiện các lỗi mục tiêu nhưng còn sai diễn đạt.

Output câu trả lời đã lược context nằm trong JSON kèm báo cáo. Raw run nằm ngoài
Git tại LOCALAPPDATA/RentalSystem/rag-evaluation/<run>. Không chứa API key/JWT.
