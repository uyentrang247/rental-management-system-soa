# Kiểm tra NVIDIA API thật — 17/12/2026

Key đã được người dùng lưu trong User Secrets; không đọc giá trị ra màn hình,
không lưu vào repo hoặc artifact. GET /v1/models HTTP 200 liệt kê đúng
`nvidia/nemotron-3.5-lightning-30b-a3b`. Gọi chat completions với giá điện mẫu
3.500 VNĐ/kWh: HTTP 200, JSON supported=true, đúng số/đơn vị và chunk ID;
khoảng 1,26 giây. Giá này là dữ liệu mẫu, không khẳng định biểu giá của tenant.

## Thử qua chatbot có đăng nhập

| Câu | HTTP | Thời gian | Kết quả |
|---|---:|---:|---|
| Điều kiện đặt hàng cho phòng đang thuê | 200 | 1,484 giây | Nguồn FAQ-06, Grounded=true; trả nguyên nguồn sau hậu kiểm. |
| Chọn số lượng vượt tồn kho | 200 | 0,976 giây | Nguồn FAQ-05, hậu kiểm đạt; hệ thống từ chối đơn vượt tồn. |
| Sơn lại tường màu khác | 200 | 0,137 giây | Thiếu chính sách: từ chối, không dẫn nguồn giả. |
| Giá điện trọ hiện tại | 200 | 0,027 giây | Phạm vi tenant chỉ có FAQ: NoPolicyEvidence, không đoán giá. |

Hai câu từ chối được chặn trước LLM, không tính thời gian này thành tốc độ
NVIDIA generation. Câu FAQ-06 vẫn bị verifier bác raw output nên dùng fallback
nguyên nguồn; không gọi đây là model tự trả đúng toàn bộ mà không cần hậu kiểm.
Readiness HTTP 200 Healthy, NVIDIA ModelAccessible, local ModelAvailable.

## Vấn đề phát hiện và đã sửa

Prompt ban đầu quá thiên về từ chối: hai câu có đáp án FAQ bị model trả
supported=false. Thử A/B bằng cùng câu/chunk công khai cho thấy cách diễn đạt
ưu tiên trả lời khi nguồn đã nêu rõ khắc phục câu FAQ, trong khi câu giảm Wi-Fi
không được tài liệu nêu vẫn bị từ chối. Chỉ sửa prompt NVIDIA, không nới gate,
phân quyền hoặc hậu kiểm tài chính.

Thêm chuẩn hóa supported=false về answer rỗng/citations rỗng để không đưa
trích dẫn không liên quan của lời từ chối ra như chứng cứ. Test hồi quy này
thất bại trước sửa; sau sửa toàn bộ **189/189 test RAG đạt**.

[Chi tiết kết quả không chứa credential](2026-12-17-nvidia-smoke.json).
Đây là smoke test, chưa chạy/chấm đủ 32 câu NVIDIA, chưa kết luận accuracy hay
P95 từ bốn câu. Tài khoản demo được dùng theo hợp đồng ACTIVE và quyền tài liệu
thật; các phép thử ghi tám tin nhắn tổng cộng trước/sau điều chỉnh prompt.

RAG đang chạy tại localhost:5006, provider chính NVIDIA; Ollama vẫn dự phòng
khi cloud thiếu key/lỗi dịch vụ/JSON lỗi. Không retry bằng Ollama khi NVIDIA
từ chối hợp lệ. Phần NVIDIA và điều chỉnh lần này chưa commit/push.
