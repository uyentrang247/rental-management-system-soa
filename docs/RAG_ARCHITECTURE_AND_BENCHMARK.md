# Kiến Trúc & Thực Nghiệm Phân Hệ Chatbot RAG (`services/rag-service`)

Tài liệu tổng hợp thiết kế kỹ thuật, lý do lựa chọn công nghệ tương thích với kiến trúc SOA của đồ án và kết quả đo lường thực nghiệm (đồng nhất với bài giảng *Các kỹ thuật cốt lõi trong hệ thống RAG*).

## 1. Bối cảnh hệ thống: Multi-Landlord × Multi-Branch
Hệ thống quản lý nhà trọ được thiết kế cho **nhiều chủ trọ (`LandlordId`)**, mỗi chủ trọ quản lý **nhiều dãy trọ / chi nhánh (`BranchId`)**.
Do đó, phân quyền kho tri thức được áp dụng **ngay ở tầng Retrieval (Metadata Pre-Filtering)** chứ không chỉ ẩn ở giao diện:
- Tài liệu do Chủ trọ tải lên gắn `LandlordId` và `BranchId` (`NULL` = áp dụng toàn chuỗi của chủ trọ; có giá trị = áp dụng riêng chi nhánh đó và được ưu tiên điểm khi trùng chủ đề).
- Khi `TENANT` gửi câu hỏi, `rag-service` chuyển tiếp JWT sang `contract-service` (`GET /api/contracts?status=ACTIVE`) để lấy đúng `(LandlordId, BranchId)` của khách đang thuê.

## 2. Lựa chọn công nghệ tương thích với Project & So sánh
| Thành phần | Công nghệ chọn | Lý do chọn phù hợp với Project (và khi so với phương án khác) |
| :--- | :--- | :--- |
| **Runtime & API** | ASP.NET Core 8 Web API (`:5006`) | Đồng nhất 100% stack với 5 microservice còn lại (`auth`, `room`, `contract`, `billing`, `commerce`), dùng chung JWT + `ActiveAccountMiddleware`. |
| **Trích xuất tài liệu** | `PdfPig` (`.pdf`), `ZipArchive` + `XDocument` (`.docx` giữ nguyên Heading & Table), UTF-8 (`.md`/`.txt`) | Không phụ thuộc Python sidecar hay dịch vụ ngoài; giữ nguyên cấu trúc bảng biểu giá điện/nước dưới dạng Markdown table. |
| **Chunking** | **Structure-Aware Recursive** (`320 tokens`, `15% overlap`, giữ `HeadingPath`, `ArticleNumber`, `ParentContent`) | Phù hợp tài liệu nội quy/điều khoản/bảng biểu: không cắt ngang bảng giá, giữ nguyên ngữ cảnh mục cha (Parent-Child Retrieval) và định danh nguồn rõ ràng. |
| **Embedding Model** | **Ollama `bge-m3`** (1024 chiều, đa ngôn ngữ hỗ trợ tiếng Việt tốt) | Có trong danh mục khuyến nghị của bài giảng (`BAAI/bge-m3`), chạy local 100% không tốn phí API, lưu kèm `EmbeddingModel` & `EmbeddingDimension` để chống **Embedding Drift**. |
| **Vector Store & Sparse Index** | **SQLite (`rag.db`)** + **FTS5 (BM25)** + `EmbeddingBlob` (Cosine Similarity in-memory) | Tuân thủ đúng kiến trúc **Database-per-Service** của 5 service còn lại; chạy 1-click trên Windows không cần Docker/Chroma/Qdrant riêng; quy mô hàng nghìn chunk tính Cosine < 5ms; hỗ trợ metadata pre-filtering & versioning (`Version`, `Status = ACTIVE/ARCHIVED`). |
| **Retrieval** | **Hybrid Search (Dense Cosine + Sparse BM25) gộp bằng RRF ($k=60$)** + Reranking nhẹ + Threshold Gate | Không cộng trực tiếp điểm Cosine và BM25 vì khác thang điểm; vừa hiểu ngữ nghĩa đồng nghĩa (Dense), vừa bắt chính xác mã số/giá tiền/tên riêng (Sparse). |
| **LLM & Grounding** | **Dual LLM (`Auto`):** **Google Gemini `gemini-3.5-flash-lite`** (chính, ~1–1.5s, key lưu trong `dotnet user-secrets` qua header `x-goog-api-key`) + **tự động dự phòng Ollama `qwen3:1.7b`** (offline/hết quota) + **Post-Generation Verifier** | Cân bằng tối ưu giữa tốc độ phản hồi thực tế (~1.2s trên máy không có GPU rời) và độ tin cậy cao khi mất mạng/hết quota; ép `temperature = 0`, JSON Schema cố định, luật trọng tâm & áp dụng tình huống; hậu kiểm `cited_chunk_ids` và số liệu (`AnswerVerifier`) chống bịa. |

## 3. Pipeline 2 Pha
1. **Indexing Pipeline (`POST /api/rag/documents/upload`, `/text`):**
   `Upload (.docx/.pdf/.md/.txt)` → `DocumentExtractor` (làm sạch, giữ bảng & số trang) → `TextChunker` (Structure-Aware 320t, overlap 15%) → `OllamaEmbeddingClient` (`bge-m3`) → `RagVectorStore` (`rag.db` + FTS5 + tự động tăng `Version` và archive bản cũ).
2. **Query Pipeline (`POST /api/rag/ask`):**
   `TenantScopeResolver` (lấy `LandlordId`, `BranchId`, `RoomCode`, `ContractCode` từ JWT) → `QueryRouter` (xử lý xã giao, chặn injection/hỏi xàm, mở rộng từ khóa chung chung + gợi ý câu hỏi liên quan, chuẩn hóa viết tắt/teen-code tiếng Việt, khóa ngữ cảnh nối tiếp nhiều lượt và tách chủ đề mới bằng Raw-First) → `HybridRetriever` (BM25 + Dense `bge-m3` + RRF `k=60` + Rerank ưu tiên chi nhánh + Threshold Gate) → `CompositeLlmClient` (`GeminiLlmClient` Top-4 context → fallback `OllamaClient` Top-2 context) → `AnswerVerifier` (hậu kiểm nguồn & số liệu, cho phép lặp lại số liệu do khách nêu trong câu hỏi; nếu lệch tự động fallback trích đúng 1–2 dòng trọng tâm).

## 4. Kết quả thực nghiệm (Golden Dataset 26 câu hỏi)
Chạy bằng `dotnet test tests/rag-service.tests --logger "console;verbosity=detailed"` (cố định tập dữ liệu & câu hỏi, thay đổi từng yếu tố Chunking / Retrieval):

| Cấu hình thí nghiệm | Số Chunks | Recall@3 | Recall@5 | Precision@3 | MRR | nDCG@5 | Refusal Accuracy |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| `FixedSize (320t, 0%) + HybridRrf` | 7 | 100% | 100% | 41% | 0.98 | 0.98 | 100% |
| `Recursive (320t, 15%) + HybridRrf` | 11 | 100% | 100% | 68% | 1.00 | 1.00 | 100% |
| `StructureAware (320t, 15%) + SparseBm25` | 23 | 100% | 100% | 36% | 1.00 | 1.00 | 100% |
| `StructureAware (320t, 15%) + DenseVector` | 23 | 86% | 86% | 32% | 0.83 | 0.84 | 100% |
| **`StructureAware (320t, 15%) + HybridRrf` (Đề xuất)** | **23** | **100%** | **100%** | **36%** | **0.98** | **0.98** | **100%** |

**Nhận xét khoa học từ bảng số liệu:**
- `StructureAware` chia mịn thành 23 đơn vị tri thức độc lập theo đúng từng **Điều/Khoản/Mục FAQ** (nên `Precision@3` thấp hơn `Recursive` 11 chunk vì mỗi câu hỏi thường chỉ có đúng 1 điều khoản liên quan trong Top-3 = 1/3 ≈ 33–36%, tránh gộp nhiều điều không liên quan vào 1 chunk gây dài dòng và cắt mất ranh giới điều khoản).
- `HybridRrf` khắc phục hoàn toàn điểm yếu của `DenseVector` đơn lẻ (tăng `Recall@3` từ **86% → 100%**, `MRR` từ **0.83 → 0.98**) nhờ kết hợp BM25 cho các mã số, giá tiền và cụm từ chính xác, đồng thời giữ khả năng hiểu ngữ nghĩa khi khách diễn đạt khác từ khóa với `bge-m3`.
- Tỷ lệ từ chối đúng câu hỏi ngoài phạm vi / hỏi xàm / prompt injection đạt **100%**.

## 5. Kiểm thử Đa chủ trọ × Đa chi nhánh & Đánh giá chất lượng câu trả lời thực tế
- **Bộ dữ liệu mẫu 3 Chủ trọ độc lập × 4 Cơ sở × 4 Khách thuê** (mật khẩu chung `123456`):
  - `chutro` (Chuỗi Ánh Dương): CS An Dương Vương (`khachthue` – `P102`) & CS Ngô Mây (`khachthue2` – `B102`).
  - `chutro2` (Nhà trọ Bình Minh): CS Ghềnh Ráng (`khachthue3` – `BM101`) — nước khoán 100k, cho nuôi mèo/chó nhỏ < 5kg.
  - `chutro3` (Khu trọ Cao cấp Hoa Sen): CS Xuân Diệu (`khachthue4` – `HS301`) — không đóng cổng (nhận diện khuôn mặt 24/7), nước miễn phí, cấm bếp gas, cọc 2 tháng.
- **Kết quả kiểm thử tự động & thực tế:**
  - **225/225 Unit & Integration Tests** toàn solution PASS (riêng `tests/rag-service.tests`: **55/55 PASS**, gồm kiểm thử cô lập 3 chủ trọ, lịch sử chat `GET /api/rag/history`, tiếng Việt viết tắt/không dấu, và Dual LLM fallback).
  - **Stress-test 10 câu hỏi hoàn toàn mới (Unseen Live Eval)** gồm câu cọc lóc (`"rác?"`, `"thang máy"`, `"mất thẻ"`), câu kể lể dài dòng (sạc xe máy điện, trả phòng sớm, bếp gas mini) và câu ngoài tài liệu (lắp máy giặt riêng, xuất hóa đơn VAT): **10/10 PASS**, tốc độ trung bình **1.18 giây/câu**, **0% bịa số liệu**, **0% rò rỉ chéo chủ trọ**.
