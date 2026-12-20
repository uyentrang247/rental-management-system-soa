# Câu “cọc”: nhiều đoạn nguồn không cần fallback

Hậu kiểm chấp nhận một đoạn nguyên văn như trước, hoặc chuỗi nguyên văn đầy đủ
các child chunk được dẫn theo thứ tự citation (loại trùng). Không chấp nhận ghép
câu rời, bỏ điều kiện, thêm nhận định hoặc tráo số giữa các nguồn. Kiểm tra nguồn
thuộc retrieval và kiểm tra số liệu vẫn giữ nguyên; không lấy parent context.

- Test positive mới đã FAIL trước sửa và PASS sau sửa.
- 201/201 test RAG đạt, gồm test đa nguồn không mất điều kiện và test controller
  câu “cọc”: giữ đúng toàn bộ answer, 2 sources, Grounded=true,
  NumericCheckPassed=true, có lưu message. Đây là test với model giả lập.
- Gọi NVIDIA thật run 20261217-063725-07f569, cùng context baseline Q18:
  2 nguồn doc2_v1_c006 và doc2_v1_c007, supported=true, citationValid=true,
  guardAccepted=true; 10,96 giây, không lỗi, không fallback inference.
  Bao gồm cọc giữ chỗ, cọc hợp đồng, hạn báo trước, thời điểm và điều kiện hoàn
  cọc, ngoại lệ khi trả trước hạn. Corpus thí nghiệm, không phải biểu phí thực
  của tenant demo. Đầu ra là adapter trích nguyên văn nguồn model chọn.

Kết quả live kiểm tra generator + verifier; test controller kiểm tra nhánh
không fallback. Không tuyên bố toàn bộ 43 câu đã gọi lại cloud ở lượt sửa này.
Báo cáo trước về Q18 cần fallback phản ánh trạng thái trước thay đổi này.
