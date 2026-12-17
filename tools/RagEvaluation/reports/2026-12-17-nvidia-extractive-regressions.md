# Sửa diễn đạt và cờ từ chối NVIDIA

## Thay đổi

Bổ sung phân biệt ưu đãi chưa được quy định với tiền đề giá sai: biểu phí thường
không chứng minh có/không có ưu đãi. Trường hợp thiếu chính sách ưu đãi phải
supported=false, answer rỗng và không dẫn nguồn.

Chỉnh prompt đơn thuần đã sửa H09 nhưng vẫn còn tên sai và diễn giải mức tối
thiểu tính phí thành yêu cầu sử dụng. Do đó bật Nvidia:ExtractiveAnswers=true:
NVIDIA chọn nguồn và quyết định từ chối, adapter trả nguyên văn child chunk đã
truy xuất. Không chèn lời model, không lấy parent expansion, không lấy nguồn
không dẫn. Citation không hợp lệ chuyển về từ chối. False không được nâng thành
true. Hậu kiểm controller giữ nguyên; Ollama dự phòng giữ nguyên.

Đây là đầu ra đã xử lý của pipeline, **không phải raw prose NVIDIA**. Câu trả lời
có thể dài hơn và chứa điều khoản phụ trong cùng đoạn. Có thể tắt chế độ bằng
cấu hình khi thử nghiệm; không coi kết quả này là năng lực tổng hợp của model.

## Kiểm chứng

- Test mới tái hiện lỗi adapter trả tên/điều kiện sai đã FAIL trước khi sửa.
  Sau sửa: 196/196 test RAG đạt, gồm nguồn hợp lệ, citation không tồn tại và
  supported=false dù có nguồn gây nhiễu.
- Run 20261217-061322-d1f1ec: 11 câu, 0 lỗi API/schema, 6,76 giây trung bình.
  9 câu có bằng chứng đều supported=true và guardAccepted=true. H09/H10 từ chối
  đúng. H01/H02 lấy nguyên văn mốc sau ngày mùng 10; H05 giữ nguyên điều khoản
  tính nước, không thêm yêu cầu sử dụng; H07 không tự viết sai tên nội quy.
- Run 20261217-061454-f56344: 32 câu, context giống baseline, 0 lỗi API/schema,
  6,57 giây trung bình. 26 câu có bằng chứng đều supported=true; 6 negative đều
  false. Q13/Q31 chỉ chứa tên nguồn thật; Q27/Q28 trả biểu phí đúng đầy đủ.
  25/26 positive qua strict verifier. Q18 hỏi ngắn “cọc” dẫn 3 đoạn đầy đủ;
  verifier chỉ chấp nhận một đoạn nguyên văn nên controller còn phải fallback
  về đoạn riêng. Không nới verifier để nâng điểm.
- Hai run gọi trực tiếp NVIDIA, không fallback inference. Tám negative đều
  supported=false trong hai bộ này. Đây là bộ hồi quy phát triển, không phải
  bằng chứng không còn lỗi ở mọi cách hỏi.
- API thật demo.khach01: câu vượt tồn kho trả nguyên FAQ-05, grounded=true,
  numericCheckPassed=true. Readiness Healthy. Dịch vụ RAG đã khởi động lại 5006.

Bộ đánh giá force-llm bỏ qua router/gate để kiểm tra generator. Không dùng các
kết quả này để khẳng định toàn bộ end-to-end 43 câu đều trả lời: gate coverage
cũ vẫn có thể từ chối nhầm một số cách hỏi. Không thay đổi dữ liệu chính sách
thực của tenant. Báo cáo JSON kèm theo lưu đầu ra đã xử lý, không lưu key/JWT.
