using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

/// <summary>
/// Gemini API Free Tier / Cloud LLM Provider (mặc định: gemini-2.5-flash, phản hồi 1-2 giây, nhẹ RAM máy).
/// Ép responseMimeType = application/json + temperature = 0 + systemInstruction chặt chẽ để không bịa ngoài tài liệu.
/// </summary>
public class GeminiLlmClient(HttpClient client, IConfiguration configuration) : ILlmGenerator
{
    private static readonly JsonSerializerOptions UnsafeJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private string ApiKey => (configuration["Gemini:ApiKey"] ?? Environment.GetEnvironmentVariable("GEMINI_API_KEY") ?? "").Trim();
    private string Model => (configuration["Gemini:Model"] ?? "gemini-3.5-flash-lite").Trim();

    public string ProviderName => $"Gemini({Model})";
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    public async Task<GroundedLlmResult> GenerateGroundedAsync(
        string question,
        IReadOnlyList<RetrievedChunk> chunks,
        IReadOnlyList<(string Question, string Answer)>? history,
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
            throw new InvalidOperationException("Gemini API key chưa được cấu hình.");

        var contextItems = OllamaClient.BuildContextPayload(chunks);
        var hasHistory = history is { Count: > 0 } && question.Length <= 100;
        var lastTurn = hasHistory ? history![^1] : default;
        var prevAnswerShort = hasHistory && lastTurn.Answer.Length > 180 ? lastTurn.Answer[..180] : lastTurn.Answer;

        var userPayload = JsonSerializer.Serialize(
            hasHistory
                ? (object)new { question, prev_q = lastTurn.Question, prev_a = prevAnswerShort, chunks = contextItems }
                : new { question, chunks = contextItems },
            UnsafeJsonOptions);

        var requestBody = new
        {
            systemInstruction = new
            {
                parts = new[]
                {
                    new
                    {
                        text =
                            "Bạn là trợ lý nhà trọ thông minh, trò chuyện tự nhiên, đi thẳng vào trọng tâm bằng tiếng Việt (2-4 câu ngắn gọn, giữ đúng mọi con số/giá tiền/thời hạn từ tài liệu). " +
                            "QUY TẮC ÁP DỤNG TÌNH HUỐNG (RẤT QUAN TRỌNG): Nếu khách hỏi một tình huống cụ thể (ví dụ: người thân lên ở cùng 5 ngày thêm 3 người, trả phòng trước 20 ngày, ngủ qua đêm 4 đêm...), hãy DỰA TRÊN quy định liên quan có trong `chunks` (sức chứa tối đa của phòng, số đêm miễn phí, mức phụ thu/người/đêm, thời hạn báo trước, thủ tục CCCD...) để phân tích và trả lời trực tiếp cho tình huống của khách — TUYỆT ĐỐI KHÔNG trả `supported = false` khi tài liệu đã có quy định liên quan! Nếu chỉ cùng chủ đề nhưng không có quy định cho đúng đối tượng hoặc điều kiện được hỏi, trả `supported = false`. Không suy diễn im lặng thành cho phép, cấm hoặc không giảm giá. " +
                            "QUY TẮC TRỌNG TÂM: Hỏi gì trả lời ĐÚNG ý đó. TUYỆT ĐỐI KHÔNG nhắc thêm quy định khác nằm cùng đoạn mà khách KHÔNG hỏi (ví dụ khách hỏi ngủ qua đêm hoặc ở thêm người thì KHÔNG nhắc tới chó mèo/thú cưng). " +
                            "Nếu khách chỉ gõ từ khóa chung chung (ví dụ 'tiền điện nước'), hãy tóm tắt ngắn gọn bảng giá/quy định chính liên quan trong 2-3 câu. " +
                            "QUY TẮC XƯNG HÔ: Gọi khách thuê là 'bạn', gọi bạn bè/người thân của khách là 'bạn của bạn' hoặc 'người thân của bạn'. TUYỆT ĐỐI không dùng đại từ 'tôi'. " +
                            "QUY TẮC HỘI THOẠI: Nếu có `prev_q`/`prev_a`, hiểu `question` là câu hỏi tiếp nối cuộc trò chuyện đó. " +
                            "QUY TẮC CĂN CỨ TUYỆT ĐỐI: CHỈ sử dụng con số/điều khoản có trong `chunks` (hoặc số liệu do chính khách nêu trong `question`). Không tự bịa đơn giá hay quy định ngoài tài liệu. " +
                            "Trả đúng JSON: {\"supported\": boolean, \"answer\": string, \"cited_chunk_ids\": string[]}."
                    }
                }
            },
            contents = new[]
            {
                new
                {
                    role = "user",
                    parts = new[] { new { text = userPayload } }
                }
            },
            generationConfig = new
            {
                temperature = 0,
                maxOutputTokens = 260,
                responseMimeType = "application/json"
            }
        };

        var url = $"/v1beta/models/{Uri.EscapeDataString(Model)}:generateContent";
        using var httpReq = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(requestBody)
        };
        httpReq.Headers.Add("x-goog-api-key", ApiKey);
        using var response = await client.SendAsync(httpReq, cancellationToken);
        response.EnsureSuccessStatusCode();

        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var text = doc.RootElement
            .GetProperty("candidates")[0]
            .GetProperty("content")
            .GetProperty("parts")[0]
            .GetProperty("text")
            .GetString();

        if (string.IsNullOrWhiteSpace(text))
            throw new JsonException("Gemini không trả nội dung.");

        var cleanedJson = StripMarkdownFences(text);
        var parsed = JsonSerializer.Deserialize<GeminiGroundedDto>(cleanedJson)
            ?? throw new JsonException("Gemini không trả JSON hợp lệ.");

        return new GroundedLlmResult(
            Supported: parsed.Supported,
            Answer: parsed.Answer?.Trim() ?? "",
            CitedChunkIds: parsed.CitedChunkIds ?? [],
            FollowUpQuestions: []);
    }

    private static string StripMarkdownFences(string raw)
    {
        var s = raw.Trim();
        if (s.StartsWith("```"))
        {
            var firstNewline = s.IndexOf('\n');
            if (firstNewline > 0) s = s[(firstNewline + 1)..];
            if (s.EndsWith("```")) s = s[..^3];
        }
        return s.Trim();
    }

    private sealed class GeminiGroundedDto
    {
        [JsonPropertyName("supported")]
        public bool Supported { get; set; }

        [JsonPropertyName("answer")]
        public string? Answer { get; set; }

        [JsonPropertyName("cited_chunk_ids")]
        public string[]? CitedChunkIds { get; set; }
    }
}
