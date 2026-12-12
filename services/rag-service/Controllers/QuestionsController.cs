using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Models;
using RentalManagement.Services.Rag.Services;

namespace RentalManagement.Services.Rag;

[ApiController]
[Authorize(Roles = "TENANT")]
[Route("api/rag")]
public class QuestionsController : ControllerBase
{
    private const string MissingAnswer = "Mình chưa có đủ thông tin trong tài liệu nội quy hiện tại để trả lời câu hỏi này. Bạn vui lòng liên hệ trực tiếp quản lý khu trọ để được xác nhận.";

    private readonly FaqRetriever? _legacyRetriever;
    private readonly OllamaClient? _legacyOllama;
    private readonly ILlmGenerator _llm;
    private readonly RagVectorStore? _store;
    private readonly HybridRetriever? _hybridRetriever;
    private readonly ITenantScopeResolver? _scopeResolver;

    [ActivatorUtilitiesConstructor]
    public QuestionsController(
        RagVectorStore store,
        HybridRetriever hybridRetriever,
        ILlmGenerator llm,
        ITenantScopeResolver scopeResolver)
    {
        _store = store;
        _hybridRetriever = hybridRetriever;
        _llm = llm;
        _scopeResolver = scopeResolver;
    }

    // Legacy constructor preserved for backward-compatibility with existing QuestionTests
    public QuestionsController(FaqRetriever retriever, OllamaClient ollama)
    {
        _legacyRetriever = retriever;
        _legacyOllama = ollama;
        _llm = ollama;
    }

    [HttpPost("ask")]
    public async Task<ActionResult<ApiResponse<QuestionAnswer>>> Ask(QuestionRequest request, CancellationToken cancellationToken)
    {
        var question = request.Question.Trim();

        // Legacy in-memory path (used when constructed directly with FaqRetriever in legacy unit tests)
        if (_hybridRetriever is null || _store is null)
        {
            var faq = _legacyRetriever!.Find(question);
            if (faq is null)
                return ApiResponse<QuestionAnswer>.Ok(new(MissingAnswer, []));

            try
            {
                var answer = await _legacyOllama!.GenerateAsync(question, faq, cancellationToken);
                return string.IsNullOrWhiteSpace(answer)
                    ? ApiResponse<QuestionAnswer>.Ok(new(MissingAnswer, []))
                    : ApiResponse<QuestionAnswer>.Ok(new(answer, [new(faq.Id, faq.Title)]));
            }
            catch (Exception exception) when (exception is HttpRequestException or JsonException or NotSupportedException ||
                                               exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                return StatusCode(503, ApiResponse<QuestionAnswer>.Fail(
                    "Dịch vụ hỏi đáp đang gián đoạn. Vui lòng thử lại.", 503));
            }
        }

        // Full Hybrid RAG Pipeline
        var sw = Stopwatch.StartNew();
        long.TryParse(User?.FindFirstValue(ClaimTypes.NameIdentifier), out var tenantUserId);
        var sessionId = string.IsNullOrWhiteSpace(request.SessionId) ? Guid.NewGuid().ToString("N") : request.SessionId.Trim();
        var bearer = ExtractBearerToken();

        var scope = _scopeResolver is not null
            ? await _scopeResolver.ResolveAsync(tenantUserId, bearer, request.ContractId, cancellationToken)
            : new TenantScope(tenantUserId, null, null, request.ContractId);

        // Nếu khách hỏi trực tiếp mình đang ở phòng nào / trọ nào / hợp đồng nào -> trả lời đúng từ scope hợp đồng ACTIVE
        var normQ = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(question));
        if (IsAskingOwnTenancyInfo(normQ))
        {
            sw.Stop();
            string tenancyReply;
            if (scope.ContractId.HasValue && !string.IsNullOrWhiteSpace(scope.RoomCode))
            {
                var branchDoc = _store.GetDocuments(scope.LandlordId)
                    .FirstOrDefault(d => d.Status == "ACTIVE" && d.LandlordId == scope.LandlordId && d.BranchId == scope.BranchId)
                    ?? _store.GetDocuments(scope.LandlordId)
                        .FirstOrDefault(d => d.Status == "ACTIVE" && d.LandlordId == scope.LandlordId);
                var policyName = branchDoc?.Title ?? $"Chi nhánh #{scope.BranchId}";
                tenancyReply = $"Bạn hiện đang có hợp đồng hiệu lực **{scope.ContractCode ?? $"#{scope.ContractId}"}** tại phòng **{scope.RoomCode}** (áp dụng tài liệu: *{policyName}*). Mọi câu hỏi về giá điện nước, giờ đóng cổng hay nội quy mình sẽ tự động tra cứu đúng theo cơ sở này cho bạn.";
            }
            else
            {
                tenancyReply = "Hiện tài khoản của bạn chưa có hợp đồng thuê phòng nào đang hiệu lực (ACTIVE). Bạn có thể vào mục **Tìm phòng trống khác** để xem các nhà trọ và chi nhánh đang mở thuê, hoặc liên hệ chủ trọ để kích hoạt hợp đồng.";
            }

            var msgId = _store.SaveChatMessage(
                sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                question, null, "TENANT_SCOPE_INFO", tenancyReply, [], 1.0, true, sw.ElapsedMilliseconds);

            return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                Answer: tenancyReply,
                Sources: [],
                SessionId: sessionId,
                MessageId: msgId,
                FollowUpSuggestions: ["Giá điện, nước và phí dịch vụ tính thế nào?", "Mấy giờ đóng cổng?", "Có được nuôi thú cưng không?"],
                Verification: new VerificationInfo(true, true, "ScopeResolver", 1.0, null, "TENANT_SCOPE_INFO")));
        }

        var history = _store.GetRecentSessionHistory(sessionId, tenantUserId, maxTurns: 3);
        var routed = QueryRouter.Route(question, history);

        // Step 1: Direct reply for Chitchat / Blocked Injection / Off-topic / Private personal data
        if (routed.DirectReply is not null)
        {
            sw.Stop();
            var isAnswered = routed.Intent == "CHITCHAT";
            var msgId = _store.SaveChatMessage(
                sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                question, null, routed.Intent, routed.DirectReply, [], 0, isAnswered, sw.ElapsedMilliseconds);

            return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                Answer: routed.DirectReply,
                Sources: [],
                SessionId: sessionId,
                MessageId: msgId,
                FollowUpSuggestions: routed.Suggestions,
                Verification: new VerificationInfo(true, true, "Router", 0, null, routed.Intent)));
        }

        // Step 2: Raw-First Hybrid Retrieval + Context Fallback
        // Luôn tìm bằng câu hỏi hiện tại trước để khi khách chuyển sang chủ đề mới (VD: từ ngủ qua đêm -> giờ đóng cửa)
        // không bị ngữ cảnh lượt trước làm nhiễu; chỉ dùng câu hỏi nối ngữ cảnh khi câu hiện tại mơ hồ không tự khớp được.
        List<RetrievedChunk> retrieved;
        string effectiveMode;
        string usedQuery = question;
        bool isFollowUpUsed = false;

        if (routed.Intent == "POLICY_QUERY_CONFIRM_FOLLOWUP")
        {
            // Câu xác nhận / nối tiếp trực tiếp ("được miễn phí thật à", "đúng không", "thế còn...") -> dùng ngữ cảnh lượt trước
            usedQuery = routed.EffectiveQuery;
            isFollowUpUsed = true;
            (retrieved, effectiveMode) = await _hybridRetriever.RetrieveAsync(
                query: routed.EffectiveQuery,
                landlordId: scope.LandlordId,
                branchId: scope.BranchId,
                topK: 4,
                candidatePool: 15,
                mode: RetrievalMode.HybridRrf,
                cancellationToken: cancellationToken);
        }
        else if (routed.Intent == "POLICY_QUERY_FOLLOWUP")
        {
            var (rawRetrieved, rawMode) = await _hybridRetriever.RetrieveAsync(
                query: question,
                landlordId: scope.LandlordId,
                branchId: scope.BranchId,
                topK: 4,
                candidatePool: 15,
                mode: RetrievalMode.HybridRrf,
                cancellationToken: cancellationToken);

            // Nếu câu hỏi tự thân đã khớp rất rõ (score >= 1.8), xem là chủ đề mới, không trộn lịch sử cũ
            if (rawRetrieved.Count > 0 && rawRetrieved[0].FinalScore >= 1.8)
            {
                retrieved = rawRetrieved;
                effectiveMode = rawMode;
            }
            else
            {
                (retrieved, effectiveMode) = await _hybridRetriever.RetrieveAsync(
                    query: routed.EffectiveQuery,
                    landlordId: scope.LandlordId,
                    branchId: scope.BranchId,
                    topK: 4,
                    candidatePool: 15,
                    mode: RetrievalMode.HybridRrf,
                    cancellationToken: cancellationToken);
                usedQuery = routed.EffectiveQuery;
                isFollowUpUsed = true;
            }
        }
        else
        {
            usedQuery = routed.EffectiveQuery;
            (retrieved, effectiveMode) = await _hybridRetriever.RetrieveAsync(
                query: routed.EffectiveQuery,
                landlordId: scope.LandlordId,
                branchId: scope.BranchId,
                topK: 4,
                candidatePool: 15,
                mode: RetrievalMode.HybridRrf,
                cancellationToken: cancellationToken);
        }

        if (retrieved.Count == 0)
        {
            sw.Stop();
            var msgId = _store.SaveChatMessage(
                sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                question, routed.EffectiveQuery != question ? routed.EffectiveQuery : null,
                routed.Intent, MissingAnswer, [], 0, false, sw.ElapsedMilliseconds);

            return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                Answer: MissingAnswer,
                Sources: [],
                SessionId: sessionId,
                MessageId: msgId,
                FollowUpSuggestions: routed.Suggestions.Length > 0
                    ? routed.Suggestions
                    : ["Giá điện, nước và phí dịch vụ tính thế nào?", "Số hotline quản lý khu trọ?"],
                Verification: new VerificationInfo(false, true, effectiveMode, 0, routed.EffectiveQuery, routed.Intent)));
        }

        // Step 3: Grounded LLM Generation (chỉ truyền history khi thực sự là câu hỏi nối tiếp cùng chủ đề)
        try
        {
            var generated = await _llm.GenerateGroundedAsync(
                question, retrieved, isFollowUpUsed ? history : null, cancellationToken);
            if (!generated.Supported || string.IsNullOrWhiteSpace(generated.Answer))
            {
                sw.Stop();
                var msgId = _store.SaveChatMessage(
                    sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                    question, routed.EffectiveQuery != question ? routed.EffectiveQuery : null,
                    routed.Intent, MissingAnswer, [], retrieved[0].FinalScore, false, sw.ElapsedMilliseconds);

                return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                    Answer: MissingAnswer,
                    Sources: [],
                    SessionId: sessionId,
                    MessageId: msgId,
                    FollowUpSuggestions: routed.Suggestions,
                    Verification: new VerificationInfo(false, true, effectiveMode, retrieved[0].FinalScore, routed.EffectiveQuery, routed.Intent)));
            }

            // Step 4: Post-Generation Faithfulness & Numeric Verification (cho phép lặp lại số liệu do chính khách nêu trong câu hỏi)
            var verification = AnswerVerifier.Verify(generated.Answer, generated.CitedChunkIds, retrieved, question);
            if (!verification.IsValid)
            {
                sw.Stop();
                // Fallback an toàn & đúng trọng tâm: chỉ trích đúng 1-2 dòng khớp trực tiếp câu hỏi thay vì dán nguyên cả đoạn dài
                var topChunk = retrieved[0].Chunk;
                var focusedExcerpt = ExtractFocusedLines(usedQuery, topChunk.Content);
                var safeFallback = $"Theo {topChunk.DocumentTitle}:\n{focusedExcerpt}";
                var fallbackSource = BuildCitations([topChunk], retrieved);
                var msgId = _store.SaveChatMessage(
                    sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                    question, routed.EffectiveQuery != question ? routed.EffectiveQuery : null,
                    routed.Intent, safeFallback, fallbackSource, retrieved[0].FinalScore, true, sw.ElapsedMilliseconds);

                return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                    Answer: safeFallback,
                    Sources: ToLegacySources(fallbackSource),
                    SessionId: sessionId,
                    MessageId: msgId,
                    FollowUpSuggestions: MergeSuggestions(routed.Suggestions, generated.FollowUpQuestions),
                    Verification: new VerificationInfo(true, false, effectiveMode, retrieved[0].FinalScore, routed.EffectiveQuery, routed.Intent)));
            }

            sw.Stop();
            var citations = BuildCitations(verification.VerifiedChunks, retrieved);
            var savedId = _store.SaveChatMessage(
                sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                question, routed.EffectiveQuery != question ? routed.EffectiveQuery : null,
                routed.Intent, generated.Answer, citations, retrieved[0].FinalScore, true, sw.ElapsedMilliseconds);

            return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                Answer: generated.Answer,
                Sources: ToLegacySources(citations),
                SessionId: sessionId,
                MessageId: savedId,
                FollowUpSuggestions: MergeSuggestions(routed.Suggestions, generated.FollowUpQuestions),
                Verification: new VerificationInfo(true, true, effectiveMode, retrieved[0].FinalScore, routed.EffectiveQuery, routed.Intent)));
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or NotSupportedException ||
                                           exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return StatusCode(503, ApiResponse<QuestionAnswer>.Fail(
                "Dịch vụ hỏi đáp đang gián đoạn. Vui lòng thử lại.", 503));
        }
    }

    [HttpGet("history")]
    public ActionResult<ApiResponse<List<ChatHistoryItem>>> History([FromQuery] string? sessionId = null, [FromQuery] int limit = 20)
    {
        if (_store is null)
            return StatusCode(503, ApiResponse<List<ChatHistoryItem>>.Fail("Kho lưu trữ chưa sẵn sàng.", 503));

        long.TryParse(User?.FindFirstValue(ClaimTypes.NameIdentifier), out var tenantUserId);
        var items = _store.GetSessionMessages(sessionId, tenantUserId, limit);
        return ApiResponse<List<ChatHistoryItem>>.Ok(items);
    }

    [HttpPost("feedback")]
    public ActionResult<ApiResponse<object>> Feedback([FromBody] FeedbackRequest request)
    {
        if (_store is null)
            return StatusCode(503, ApiResponse<object>.Fail("Kho lưu trữ chưa sẵn sàng.", 503));

        long.TryParse(User?.FindFirstValue(ClaimTypes.NameIdentifier), out var tenantUserId);
        var ok = _store.UpdateFeedback(request.MessageId, tenantUserId, request.Rating);
        return ok
            ? ApiResponse<object>.Ok(new { messageId = request.MessageId, rating = request.Rating })
            : NotFound(ApiResponse<object>.Fail("Không tìm thấy tin nhắn cần đánh giá.", 404));
    }

    private string? ExtractBearerToken()
    {
        var auth = Request?.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(auth) || !auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return null;
        return auth["Bearer ".Length..].Trim();
    }

    private static SourceCitation[] BuildCitations(IReadOnlyList<KnowledgeChunk> chunks, IReadOnlyList<RetrievedChunk> ranked)
    {
        var scoreById = ranked.ToDictionary(r => r.Chunk.Id, r => r.FinalScore);
        return chunks.Select(c => new SourceCitation(
            Id: c.ArticleNumber ?? c.ChunkKey,
            Title: c.HeadingPath,
            DocumentTitle: c.DocumentTitle,
            HeadingPath: c.HeadingPath,
            PageNumber: c.PageNumber,
            Excerpt: c.Content.Length > 180 ? c.Content[..180] + "…" : c.Content,
            Score: scoreById.GetValueOrDefault(c.Id, 0)
        )).ToArray();
    }

    private static QuestionSource[] ToLegacySources(SourceCitation[] citations) =>
        citations.Select(c => new QuestionSource(c.Id, c.Title, c.DocumentTitle, c.PageNumber)).ToArray();

    private static string ExtractFocusedLines(string query, string chunkContent)
    {
        var qNorm = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(query));
        var qTerms = qNorm.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 2)
            .ToHashSet();

        var lines = chunkContent.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !l.StartsWith('#') && !l.Contains(" > ", StringComparison.Ordinal))
            .ToList();

        if (lines.Count <= 1 || qTerms.Count == 0)
            return chunkContent.Trim();

        var scored = lines
            .Select(line =>
            {
                var lNorm = TextChunker.NormalizeVietnamese(line);
                var score = qTerms.Count(t => lNorm.Contains(t, StringComparison.Ordinal));
                return (Line: line, Score: score);
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .Take(2)
            .Select(x => x.Line)
            .ToList();

        return scored.Count > 0 ? string.Join("\n", scored) : lines[0];
    }

    private static bool IsAskingOwnTenancyInfo(string normalized) =>
        normalized.Contains("o phong nao", StringComparison.Ordinal) ||
        normalized.Contains("phong cua toi", StringComparison.Ordinal) ||
        normalized.Contains("o tro nao", StringComparison.Ordinal) ||
        normalized.Contains("o chi nhanh nao", StringComparison.Ordinal) ||
        normalized.Contains("o co so nao", StringComparison.Ordinal) ||
        normalized.Contains("thue phong nao", StringComparison.Ordinal) ||
        normalized.Contains("hop dong cua toi", StringComparison.Ordinal);

    private static string[] MergeSuggestions(string[] routerSuggestions, string[] llmSuggestions) =>
        routerSuggestions.Concat(llmSuggestions)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToArray();
}

public record QuestionRequest(
    [Required, StringLength(500)] string Question,
    string? SessionId = null,
    long? ContractId = null);

public record QuestionSource(
    string Id,
    string Title,
    string? DocumentTitle = null,
    int? PageNumber = null);

public record QuestionAnswer(
    string Answer,
    QuestionSource[] Sources,
    string? SessionId = null,
    long? MessageId = null,
    string[]? FollowUpSuggestions = null,
    VerificationInfo? Verification = null);

public record ApiResponse<T>(bool Success, string Message, T? Data, int StatusCode)
{
    public static ApiResponse<T> Ok(T data) => new(true, "Thao tác thành công", data, 200);
    public static ApiResponse<T> Fail(string message, int status) => new(false, message, default, status);
}
