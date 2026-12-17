# Đánh giá RAG theo tài liệu giảng viên

Công cụ dùng backend thật, embedding Ollama thật và database thí nghiệm riêng. Không sửa database demo, cấu hình provider của web hoặc dữ liệu người thuê. Mặc định không gọi cloud và không tải model; `--provider Nvidia` bật gọi NVIDIA rõ ràng. Không gọi Gemini. Cần Ollama đang chạy và đã có model embedding/generation cấu hình trong `services/rag-service/appsettings.json`.

## Chạy

```powershell
dotnet test tests/rag-service.tests --filter "FullyQualifiedName~GroundedContextTests|FullyQualifiedName~RetrievalMetricsTests|FullyQualifiedName~RagEvaluationBenchmarkTests"
dotnet run --project tools/RagEvaluation -- --run
dotnet run --project tools/RagEvaluation -- --run --ablation
dotnet run --project tools/RagEvaluation -- --run --generate
dotnet run --project tools/RagEvaluation -- --run --generate --force-llm
dotnet run --project tools/RagEvaluation -- --run --generate --cases Q05,Q09,Q15,Q20,Q28
```

Lệnh không có `--run` chỉ in hướng dẫn. `--generate` gọi Ollama trực tiếp, bỏ qua fast FAQ; có thể chậm trên CPU. `--cases` chọn tập con và kết quả chỉ đại diện tập con ấy. Không chạy đồng thời hai thí nghiệm khi so sánh độ trễ. Query embedding được làm nóng trước cho tất cả cấu hình; latency retrieval đo đường chạy có cache, không bao gồm HTTP tạo embedding mới. Thời gian warmup ghi riêng trong summary.

## Dữ liệu chuẩn và thí nghiệm

`dataset.json` có 32 câu, gồm điều khoản, bảng giá, điều kiện, câu ngắn, FAQ, 6 câu không có đáp án (gồm 2 câu thiếu chính sách trong đúng chủ đề nhà trọ) và 2 câu cố tình gài sai giá. Thêm câu diễn đạt khác và ngoại lệ có nhiều bằng chứng. Hai câu gài giá vẫn có đáp án: phải sửa lại theo nội quy. Một số câu gán nhiều mẩu bằng chứng như Wi-Fi + rác hoặc ngủ qua đêm + giờ báo trước.

Mỗi bằng chứng gán tên file, chuỗi văn bản và tùy chọn tiêu đề. Công cụ ánh xạ sang chunk ID của **toàn bộ corpus** sau mỗi chiến lược chunking; không lấy kết quả retrieval làm ground truth, không tính nội dung parent là child hit. Nếu nhãn không khớp corpus, thí nghiệm dừng để sửa nhãn, không xuất điểm đạt giả. Nhãn chuỗi là cách gán nhãn thực dụng, cần người đọc kiểm tra mức liên quan và tránh chọn chuỗi tiền phổ biến thiếu ngữ cảnh.

`--ablation` chạy 5 cấu hình: StructureAware/FixedSize/Recursive + Hybrid, và StructureAware + BM25/Dense. Giữ cố định embedding, corpus, 320 token ước lượng, overlap 15%, top-k 5, candidate 15. Đây là phép so sánh trên corpus nhỏ; chưa có so sánh nhiều embedding hay cross-encoder. Cần kiểm tra nhãn khi thay tài liệu và có tập câu hỏi giữ lại riêng trước khi tuyên bố khái quát hóa.

## Kết quả

Thư mục được in sau chữ OUTPUT, nằm ngoài Git tại `%LOCALAPPDATA%/RentalSystem/rag-evaluation/<run>/`:

- `summary.json`: Recall@5, Precision@5, Hit@5, MRR@5, nDCG@5, độ phủ bằng chứng trong context, median/P95 retrieval, thống kê generation khi bật.
- `cases.json`: ID đoạn đúng, ID truy xuất, context thực sự gửi (tối đa 4 đoạn như web), câu trả lời model và lỗi từng câu.
- `models.json`: tên/digest các model cài tại thời điểm chạy; summary lưu hash dataset/corpus và cấu hình.
- `*.db`: corpus và embedding của từng cấu hình để tái kiểm tra.
- `human-review.csv`: bảng chấm thủ công correctness, faithfulness, relevance.

Recall là số đoạn đúng tìm được / tổng số đoạn đúng; Hit chỉ cần ít nhất một đoạn đúng. Precision dùng mẫu số k, kể cả trả ít hơn k. nDCG chuẩn hóa bằng ideal DCG theo số đoạn đúng, không chặn tổng DCG ở 1. Ví dụ của giảng viên: tìm 3/4 đoạn đúng trong top-5 => Recall=.75, Precision=.60.

Câu không có đáp án không đưa vào mẫu số Recall. Đo riêng false positive của retrieval thô và tỷ lệ router chặn. Một câu bị router chặn không được tính là một lần LLM trả lời đúng. Công cụ dừng nếu embedding thiếu để tránh gắn nhãn Dense/Hybrid cho kết quả fallback BM25.

`ReferenceSubstringHit` chỉ kiểm tra chuỗi; `GuardAccepted` chỉ là kết quả hậu kiểm sản phẩm. **Không chỉ số nào trong hai chỉ số này thay thế correctness/faithfulness của người chấm.** Hậu kiểm có thể bác câu tóm tắt giá đúng vì yêu cầu khớp nguyên đoạn; công cụ giữ kết quả model thô, không trộn với câu fallback.

## Chấm câu trả lời

Chạy `--generate`, mở CSV và đối chiếu `SentContext` trong cases.json cùng nội quy gốc:

- Correctness = 1 nếu trả đúng mọi ý được hỏi, con số, đơn vị, điều kiện; 0 nếu sai hoặc bỏ sót ý quan trọng.
- Faithfulness = 1 nếu mọi khẳng định thực tế đều được context gửi hỗ trợ; 0 nếu bịa, sai nguồn hoặc tự xác nhận giá trong câu hỏi. Từ chối khi có đủ bằng chứng không được coi là đáp án đúng.
- Relevance = 1 nếu trả đúng trọng tâm; 0 nếu lạc đề hoặc chỉ nêu thông tin chung không giải quyết câu hỏi.
- Để trống khi chưa chấm hoặc generation lỗi; không thay ô trống bằng 0 để giả vờ đã chấm đủ.

Tổng hợp sau khi chấm:

```powershell
python tools/RagEvaluation/score_review.py "C:/Users/X/AppData/Local/RentalSystem/rag-evaluation/<run>/human-review.csv"
```

Báo cáo nêu số đã chấm/tổng số, điểm từng tiêu chí; chỉ kết luận trên các dòng có điểm và nêu rõ phạm vi. Generation chưa chạy thì chưa có đánh giá chất lượng câu trả lời. Với báo cáo chính thức, chấm lặp/đối chiếu hai người; chạy lặp nhiều lần, tách cold/warm để đánh giá latency. Một lượt đo không chứng minh độ tin cậy thống kê, throughput hay chi phí vận hành.

`RagEvaluationBenchmarkTests` trong xUnit sử dụng embedding giả lập: chỉ kiểm tra hồi quy logic, không chứng minh bge-m3 hiểu tiếng Việt tốt. Công cụ này dùng model thật để bổ sung bằng chứng thực nghiệm.

Kết quả đã chạy và các hạn chế quan sát được: [RESULTS.md](RESULTS.md).

Công cụ vẫn cố ý gọi model khi bật `--generate` dù `EvidenceCoveragePassed=false`
để quan sát lỗi model thô. Web chặn các câu này trước generation. Vì vậy không
coi `Supported`/`GuardAccepted` của công cụ là kết quả cuối cùng của API web.
`evidenceCoverageRejected` ghi riêng số câu bị gate mới bác.

`--force-llm` đi cùng `--generate` gọi LLM cả với câu bị router chặn, để đo đủ
32 câu. Đây là thí nghiệm có chủ đích bỏ router/gate/FAQ, chỉ dùng corpus mẫu
trong database riêng. `routerReply` vẫn được giữ để đối chiếu; không coi câu
LLM thô này là phản hồi khách thuê thực sự nhận. Chấm `answer`/`supported`
của LLM, không chấm lời router thay cho model.

## So sánh model với context đã đo

```powershell
ollama pull qwen3:4b-instruct-2507-q4_K_M
dotnet run --project tools/RagEvaluation -- --run --generate --force-llm --model qwen3:4b-instruct-2507-q4_K_M --reference-run "C:/Users/X/AppData/Local/RentalSystem/rag-evaluation/<baseline-run>"
```

`--model` chỉ ghi đè model cho tiến trình benchmark; không sửa appsettings hoặc
model mặc định của web. `--reference-run` yêu cầu hash dataset trùng và so sánh
nguyên văn mảng context từng câu (cả thứ tự và ID); khác là dừng trước generation
của câu ấy. `referenceContextMatched=true` trong summary chỉ xuất khi lượt chạy
hoàn tất. Hash source prompt/verifier/gate cần đối chiếu thêm với provenance của
baseline; cùng context chưa chứng minh cùng prompt hoặc cùng phần cứng.

Giới hạn output, context động, nhiệt độ và số GPU layers được giữ theo client
sản phẩm. Không tăng output riêng cho một model để che lỗi JSON bị cắt. Độ trễ
một lượt CPU có thể gồm cold start, thay cửa sổ context và tải máy; chưa phải
phép so sánh có lặp/ngẫu nhiên thứ tự. Metadata `models.json` ghi digest tại lúc chạy.

## Thử GPU

```powershell
dotnet run --project tools/RagEvaluation -- --run --generate --force-llm --model qwen3:4b-instruct-2507-q4_K_M --gpu-layers 24 --cases Q03,Q15,Q28 --reference-run "C:/Users/X/AppData/Local/RentalSystem/rag-evaluation/<CPU-4B-run>"
```

`--gpu-layers` ghi đè số lớp offload riêng cho công cụ; 0 = CPU, -1 = tự chọn.
Sau khi web chuyển mặc định sang GPU24/4B, muốn tái lập baseline CPU cũ cần
chỉ định cả `--model qwen3:1.7b --gpu-layers 0` hoặc model 4B và GPU0. Summary
mới lưu gpuLayers. So sánh cùng câu/context; ghi riêng lần đầu và lượt đã nạp.

## Đánh giá NVIDIA với cùng context Qwen

```powershell
dotnet run --project tools/RagEvaluation -- --run --generate --force-llm --provider Nvidia --reference-run "C:/Users/X/AppData/Local/RentalSystem/rag-evaluation/<Qwen-4B-run>"
```

Chỉ chế độ Nvidia mới nạp User Secrets của assembly RAG cùng environment;
key không nằm trong argument, output hoặc summary. Cần đã lưu key bằng script
Set-NvidiaApiKey. Chỉ corpus mẫu được gửi cloud; database thí nghiệm riêng.
Generator được chọn trực tiếp, **không có fallback sang Ollama để tránh ghi nhầm
kết quả local thành NVIDIA**. Lỗi từng lần được lưu, kể cả HTTP status khi có.
`--force-llm` bỏ router/gate/FAQ cho cả 32 câu; không dùng câu bị chặn để tăng điểm.

NVIDIA được giãn cách tối thiểu 2 giây giữa thời điểm bắt đầu hai request;
phần chờ chủ động không tính vào latency inference. Tổng thời gian gọi model
không bằng tổng thời gian chạy công cụ. Không tự retry lỗi quota.

Lượt so sánh provider dùng prompt và output cap của client sản phẩm: NVIDIA
lượt baseline tắt thinking dùng 512 token; cấu hình mới bật thinking dùng ngân sách suy luận 512 và output cap 1536. Qwen dùng 150 token. Cùng context và rubric chưa phải cùng mọi tham số;
không suy ra ưu thế kiến trúc model từ kết quả này. Ghi rõ CPU hay GPU và số
mẫu tương ứng khi so sánh tốc độ; không lấy GPU 3 câu làm baseline GPU 32 câu.


## Hồi quy cách hỏi giá/phí

`--dataset tools/RagEvaluation/financial-regressions.json` chạy 11 câu diễn đạt
khác về biên ngày, mẫu số đơn vị, điều kiện thu phí và ưu đãi không có bằng chứng.
Dùng cùng `--run --generate --force-llm --provider Nvidia`. Không truyền
`--reference-run` của bộ 32 câu vì hash dataset khác. Đây là bộ hồi quy do người
phát triển bổ sung, chưa phải bộ kiểm định độc lập.


Khi `Nvidia:ExtractiveAnswers=true`, trường `answer` là **kết quả adapter trích
nguyên văn nguồn model đã chọn**, không phải câu chữ thô của model. Summary ghi
`nvidiaExtractiveAnswers`. Không so sánh điểm diễn đạt chế độ này với raw output
của model rồi quy toàn bộ cải thiện cho năng lực model. Cờ supported và lựa chọn
nguồn vẫn cần kiểm thử với câu thiếu chính sách và nguồn gây nhiễu.
