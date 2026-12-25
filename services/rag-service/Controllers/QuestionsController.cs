using System.Collections.Concurrent;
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
    private readonly RagResponseCache? _responseCache;
    private readonly IRoomCatalogClient? _roomCatalogClient;

    [ActivatorUtilitiesConstructor]
    public QuestionsController(
        RagVectorStore store,
        HybridRetriever hybridRetriever,
        ILlmGenerator llm,
        ITenantScopeResolver scopeResolver,
        RagResponseCache? responseCache = null,
        IRoomCatalogClient? roomCatalogClient = null)
    {
        _store = store;
        _hybridRetriever = hybridRetriever;
        _llm = llm;
        _scopeResolver = scopeResolver;
        _responseCache = responseCache;
        _roomCatalogClient = roomCatalogClient;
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

        // A dependency failure is not evidence that the tenant has no contract.
        if (scope.Resolution is ScopeResolution.Unavailable or ScopeResolution.Unauthorized or ScopeResolution.Forbidden
            or ScopeResolution.ContractNotFound or ScopeResolution.Ambiguous)
        {
            var (status, message) = scope.Resolution switch
            {
                ScopeResolution.Unauthorized => (401, "Phiên đăng nhập không còn hợp lệ. Vui lòng đăng nhập lại."),
                ScopeResolution.Forbidden => (403, "Bạn không có quyền truy cập thông tin hợp đồng này."),
                ScopeResolution.ContractNotFound => (404, "Không tìm thấy hợp đồng hiệu lực đã chọn. Vui lòng kiểm tra lại."),
                ScopeResolution.Ambiguous => (409, "Bạn có nhiều hợp đồng hiệu lực. Vui lòng chọn hợp đồng cần hỏi."),
                _ => (503, "Hiện chưa thể xác minh thông tin hợp đồng do dịch vụ hợp đồng đang gián đoạn. Vui lòng thử lại sau.")
            };
            return StatusCode(status, ApiResponse<QuestionAnswer>.Fail(message, status));
        }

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
                        .FirstOrDefault(d => d.Status == "ACTIVE" && d.LandlordId == scope.LandlordId && d.BranchId is null);
                var policyName = branchDoc?.Title ?? $"Chi nhánh #{scope.BranchId}";
                var termText = scope.StartDate.HasValue && scope.EndDate.HasValue
                    ? $", thời hạn từ {scope.StartDate.Value:dd/MM/yyyy} đến {scope.EndDate.Value:dd/MM/yyyy}"
                    : scope.EndDate.HasValue
                        ? $", thời hạn đến {scope.EndDate.Value:dd/MM/yyyy}"
                        : string.Empty;
                tenancyReply = $"Bạn hiện đang có hợp đồng hiệu lực {scope.ContractCode ?? $"#{scope.ContractId}"} tại phòng {scope.RoomCode}{termText} (áp dụng tài liệu: {policyName}). Mọi câu hỏi về giá điện nước, giờ đóng cổng hay nội quy mình sẽ tự động tra cứu đúng theo cơ sở này cho bạn.";
            }
            else if (scope.ContractId.HasValue)
            {
                tenancyReply = $"Bạn hiện có hợp đồng hiệu lực {scope.ContractCode ?? $"#{scope.ContractId}"}, nhưng chưa tải đủ thông tin phòng. Vui lòng kiểm tra mục Hợp đồng hoặc thử lại sau.";
            }
            else
            {
                tenancyReply = "Hiện tài khoản của bạn chưa có hợp đồng thuê phòng nào đang hiệu lực (ACTIVE). Bạn có thể vào mục Tìm phòng trống khác để xem các nhà trọ và chi nhánh đang mở thuê, hoặc liên hệ chủ trọ để kích hoạt hợp đồng.";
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

        // Clear portal instructions already have an authoritative answer; avoid both model calls.
        if (routed.Intent != "POLICY_QUERY_CONFIRM_FOLLOWUP" && FastFaqGuide.TryFind(_store, question) is { } guide)
        {
            sw.Stop();
            var evidence = new RetrievedChunk(guide.Chunk, 1, 1, 0, 0, 1, null);
            var citations = BuildCitations([guide.Chunk], [evidence]);
            var saved = _store.SaveChatMessage(sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                question, null, "FAQ_GUIDE", guide.Answer, citations, 1, true, sw.ElapsedMilliseconds);
            return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(guide.Answer, ToLegacySources(citations),
                sessionId, saved, routed.Suggestions,
                new VerificationInfo(true, true, "FaqExtractive", 1, question, "FAQ_GUIDE")));
        }

        // A public portal guide cannot establish a property's tariff. Avoid model work
        // when there is no other accessible evidence, without broadening document scope.
        var tariffQuery = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(routed.EffectiveQuery));
        string[] tariffTopics = ["gia dien", "gia nuoc", "phi gui xe", "phi wifi", "phi rac", "phi ve sinh"];
        if (tariffTopics.Any(t => (" " + tariffQuery + " ").Contains(" " + t + " ", StringComparison.Ordinal)) &&
            _store.GetAccessibleChunks(scope.LandlordId, scope.BranchId).All(c =>
                c.LandlordId == 0 && c.Category == "HUONG_DAN_HE_THONG" && c.FileName == "huong-dan-cong-khach-thue.md"))
        {
            sw.Stop();
            var saved = _store.SaveChatMessage(sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                question, null, routed.Intent, MissingAnswer, [], 0, false, sw.ElapsedMilliseconds);
            return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(MissingAnswer, [], sessionId, saved,
                routed.Suggestions, new VerificationInfo(false, true, "NoPolicyEvidence", 0, routed.EffectiveQuery, routed.Intent)));
        }

        // Scoped response cache for standalone policy queries (strictly isolated per LandlordId + BranchId)
        var rawNormalizedQuery = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(question));
        var cacheEligible = _responseCache is not null && routed.Intent is "POLICY_QUERY" or "POLICY_QUERY_GENERAL" or "POLICY_QUERY_FOLLOWUP";
        var cacheKeyQuery = cacheEligible ? rawNormalizedQuery : string.Empty;
        if (cacheEligible && _responseCache!.TryGet(scope.LandlordId, scope.BranchId, cacheKeyQuery, out var cached) && cached is not null)
        {
            sw.Stop();
            var cachedMsgId = _store.SaveChatMessage(
                sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                question, null, cached.Intent, cached.Answer, cached.Citations, cached.TopScore, true, sw.ElapsedMilliseconds);
            return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                Answer: cached.Answer,
                Sources: ToLegacySources(cached.Citations),
                SessionId: sessionId,
                MessageId: cachedMsgId,
                FollowUpSuggestions: cached.FollowUpSuggestions,
                Verification: new VerificationInfo(true, false, "CacheHit", cached.TopScore, cached.EffectiveQuery, cached.Intent)));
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

            // Bằng chứng bao phủ câu hỏi hiện tại là đủ để coi đây là chủ đề độc lập.
            // Điểm RRF có thể dưới 1.8 khi tài liệu cũ chưa được tạo embedding.
            if (rawRetrieved.Count > 0 && EvidenceCoverage.Covers(question, rawRetrieved))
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

        if (retrieved.Count == 0 || !EvidenceCoverage.Covers(usedQuery, retrieved))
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

        // A gate-hours question can be answered verbatim from a scoped policy line.
        // This avoids an LLM refusal despite an exact, current rule being available.
        var gateQuestion = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(question));
        if (gateQuestion.Contains("dong cong", StringComparison.Ordinal) &&
            (gateQuestion.Contains("may gio", StringComparison.Ordinal) || gateQuestion.Contains("bao gio", StringComparison.Ordinal)))
        {
            var gateEvidence = retrieved.FirstOrDefault(r => r.Chunk.Category == "NOI_QUY" &&
                r.Chunk.Content.Split('\n').Any(line =>
                    TextChunker.NormalizeVietnamese(line).Contains("gio dong cong", StringComparison.Ordinal)));
            var gateLine = gateEvidence?.Chunk.Content.Split('\n').FirstOrDefault(line =>
                TextChunker.NormalizeVietnamese(line).Contains("gio dong cong", StringComparison.Ordinal));
            if (gateEvidence is not null && gateLine is not null && EvidenceCoverage.Covers(question, [gateEvidence]))
            {
                var answer = gateLine.Trim().TrimStart('-').Trim().Replace("**", "", StringComparison.Ordinal);
                var citations = BuildCitations([gateEvidence.Chunk], retrieved);
                sw.Stop();
                var messageId = _store.SaveChatMessage(sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                    question, null, "POLICY_EXTRACTIVE", answer, citations, gateEvidence.FinalScore, true, sw.ElapsedMilliseconds);
                return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(answer, ToLegacySources(citations),
                    sessionId, messageId, routed.Suggestions,
                    new VerificationInfo(true, true, "PolicyExtractive", gateEvidence.FinalScore, question, "POLICY_EXTRACTIVE")));
            }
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

            // Step 4: Post-Generation verification: user input is never documentary evidence
            var verification = AnswerVerifier.Verify(generated.Answer, generated.CitedChunkIds, retrieved, usedQuery);
            if (!verification.IsValid)
            {
                sw.Stop();
                // Invalid generation is not proof that the first ranked passage answers the question.
                // Extract only complete evidence already checked against the question.
                var safeEvidence = retrieved.Where(r => EvidenceCoverage.Covers(usedQuery, [r])).ToArray();
                if (safeEvidence.Length == 0)
                {
                    var refusedId = _store.SaveChatMessage(sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                        question, usedQuery, routed.Intent, MissingAnswer, [], retrieved[0].FinalScore, false, sw.ElapsedMilliseconds);
                    return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(MissingAnswer, [], sessionId, refusedId,
                        routed.Suggestions, new VerificationInfo(false, false, effectiveMode, retrieved[0].FinalScore, usedQuery, routed.Intent)));
                }
                var topChunk = safeEvidence[0].Chunk;
                var focusedExcerpt = topChunk.Content.Trim();
                var safeFallback = $"Theo {topChunk.DocumentTitle}:\n{focusedExcerpt}";
                var fallbackSource = BuildCitations([topChunk], retrieved);
                var msgId = _store.SaveChatMessage(
                    sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                    question, routed.EffectiveQuery != question ? routed.EffectiveQuery : null,
                    routed.Intent, safeFallback, fallbackSource, retrieved[0].FinalScore, true, sw.ElapsedMilliseconds);

                if (cacheEligible && !isFollowUpUsed)
                {
                    _responseCache!.Set(
                        scope.LandlordId, scope.BranchId, cacheKeyQuery,
                        new CachedRagAnswer(safeFallback, fallbackSource, routed.Suggestions, retrieved[0].FinalScore, usedQuery, routed.Intent));
                }

                return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                    Answer: safeFallback,
                    Sources: ToLegacySources(fallbackSource),
                    SessionId: sessionId,
                    MessageId: msgId,
                    FollowUpSuggestions: routed.Suggestions,
                    Verification: new VerificationInfo(true, false, effectiveMode, retrieved[0].FinalScore, routed.EffectiveQuery, routed.Intent)));
            }

            sw.Stop();
            var citations = BuildCitations(verification.VerifiedChunks, retrieved);
            var mergedSuggestions = MergeSuggestions(routed.Suggestions, generated.FollowUpQuestions);
            var savedId = _store.SaveChatMessage(
                sessionId, tenantUserId, scope.LandlordId, scope.BranchId,
                question, routed.EffectiveQuery != question ? routed.EffectiveQuery : null,
                routed.Intent, generated.Answer, citations, retrieved[0].FinalScore, true, sw.ElapsedMilliseconds);

            if (cacheEligible && !isFollowUpUsed)
            {
                _responseCache!.Set(
                    scope.LandlordId, scope.BranchId, cacheKeyQuery,
                    new CachedRagAnswer(generated.Answer, citations, mergedSuggestions, retrieved[0].FinalScore, usedQuery, routed.Intent));
            }

            return ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                Answer: generated.Answer,
                Sources: ToLegacySources(citations),
                SessionId: sessionId,
                MessageId: savedId,
                FollowUpSuggestions: mergedSuggestions,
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

    private static readonly ConcurrentDictionary<string, List<(string Question, string Answer)>> GuestSessions = new();
    private static readonly string[] RoomIntentKeywords =
        ["phong", "trong", "re", "trieu", "gan", "truong", "dai hoc", "dia chi", "tien nghi", "goi y", "tim tro", "khu tro", "bao nhieu tien"];
    private static readonly string[] GuestDefaultSuggestions =
    [
        "Gợi ý phòng trống dưới 2.5 triệu?",
        "Khu trọ nào gần Đại học Quy Nhơn?",
        "So sánh giá điện nước giữa các khu trọ?",
        "Cách đăng ký thuê phòng và giữ chỗ 24h?"
    ];

    /// <summary>
    /// Chatbot tư vấn đa nguồn cho Khách vãng lai (Guest - không cần đăng nhập):
    /// Kết hợp phòng trống trực tiếp từ Room Service + nội quy toàn bộ khu trọ để LLM so sánh & gợi ý.
    /// </summary>
    [HttpPost("guest-ask")]
    [AllowAnonymous]
    public async Task<ActionResult<ApiResponse<QuestionAnswer>>> GuestAsk([FromBody] QuestionRequest request, CancellationToken cancellationToken)
    {
        var question = request.Question?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(question) || question.Length > 500)
            return BadRequest(ApiResponse<QuestionAnswer>.Fail("Câu hỏi phải từ 1 đến 500 ký tự.", 400));

        if (_store is null || _hybridRetriever is null)
            return StatusCode(503, ApiResponse<QuestionAnswer>.Fail("Dịch vụ hỏi đáp đang khởi tạo, vui lòng thử lại sau.", 503));

        var sessionId = string.IsNullOrWhiteSpace(request.SessionId) ? Guid.NewGuid().ToString("N") : request.SessionId.Trim();
        var guestHistory = GetGuestHistory(sessionId);

        // 1. Bảo vệ đầu vào & hướng dẫn nhanh (chặn injection, dữ liệu cá nhân, xã giao, hướng dẫn đăng ký/giữ chỗ)
        var route = QueryRouter.Route(question, guestHistory);
        if (route.DirectReply is not null)
        {
            var isChitchat = route.Intent == "CHITCHAT";
            var reply = isChitchat
                ? "Chào bạn! Mình là trợ lý tư vấn tìm trọ đa cơ sở. Mình có thể gợi ý phòng trống theo ngân sách/khu vực, so sánh giá điện nước & nội quy giữa các khu trọ, hoặc hướng dẫn đăng ký giữ chỗ 24h cho bạn."
                : route.DirectReply;

            SaveGuestTurn(sessionId, question, reply);
            return Ok(ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                reply, [], sessionId,
                FollowUpSuggestions: isChitchat ? GuestDefaultSuggestions : route.Suggestions,
                Verification: new VerificationInfo(true, true, "DirectRoute", 1.0, route.EffectiveQuery, route.Intent))));
        }

        // 2. Truy xuất song song 2 nguồn & sắp xếp ưu tiên theo đúng ý định câu hỏi
        var normQ = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(route.EffectiveQuery));
        var isRoomQuery = RoomIntentKeywords.Any(k => normQ.Contains(k, StringComparison.Ordinal));

        var roomTask = _roomCatalogClient is not null
            ? _roomCatalogClient.GetRelevantRoomChunksAsync(route.EffectiveQuery, maxBranches: isRoomQuery ? 4 : 2, cancellationToken)
            : Task.FromResult<List<RetrievedChunk>>([]);
        var policyTask = _hybridRetriever.RetrieveMultiSourceAsync(route.EffectiveQuery, topK: 5, candidatePool: 20, RetrievalMode.HybridRrf, cancellationToken);

        await Task.WhenAll(roomTask, policyTask);
        var roomChunks = roomTask.Result;
        var (policyChunks, effectiveMode) = policyTask.Result;
        var combined = isRoomQuery
            ? roomChunks.Concat(policyChunks).ToList()
            : policyChunks.Concat(roomChunks).ToList();

        if (combined.Count == 0)
        {
            return Ok(ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
                "Mình chưa tìm thấy thông tin phù hợp trong dữ liệu các khu trọ hiện tại. Bạn có thể mở Bản đồ tìm trọ hoặc hỏi cụ thể hơn về mức giá, khu vực hoặc nội quy nhé.",
                [], sessionId,
                FollowUpSuggestions: GuestDefaultSuggestions.Take(3).ToArray(),
                Verification: new VerificationInfo(false, true, effectiveMode, 0, route.EffectiveQuery, "NO_EVIDENCE"))));
        }

        // 3. Gọi LLM tổng hợp tư vấn đa cơ sở (truyền lịch sử hội thoại + fallback theo đúng ý định)
        var advisorPrompt =
            $"[Trợ lý tư vấn tìm trọ đa cơ sở cho Khách vãng lai: trả lời trực tiếp câu hỏi, so sánh/gợi ý cụ thể tên khu trọ, mã phòng, giá thuê hoặc nội quy dựa đúng trên các nguồn dữ liệu bên dưới; không bịa đặt.] {question}";
        var llmResult = await _llm.GenerateGroundedAsync(advisorPrompt, combined, guestHistory, cancellationToken);

        var hasLlmAnswer = llmResult.Supported && !string.IsNullOrWhiteSpace(llmResult.Answer);
        var finalAnswer = hasLlmAnswer ? llmResult.Answer.Trim() : BuildGuestFallbackAnswer(roomChunks, policyChunks, isRoomQuery);
        var citedChunks = hasLlmAnswer ? SelectCitedChunks(combined, llmResult.CitedChunkIds) : combined.Take(4).Select(r => r.Chunk).ToList();
        var modeTag = $"{(hasLlmAnswer ? "GuestMultiSource" : "GuestFallback")}+{effectiveMode}";

        SaveGuestTurn(sessionId, question, finalAnswer);
        return Ok(ApiResponse<QuestionAnswer>.Ok(new QuestionAnswer(
            finalAnswer,
            ToLegacySources(BuildCitations(citedChunks, combined)),
            sessionId,
            FollowUpSuggestions: MergeSuggestions(route.Suggestions, GuestDefaultSuggestions),
            Verification: new VerificationInfo(true, true, modeTag, combined[0].FinalScore, route.EffectiveQuery, "GUEST_MULTISOURCE"))));
    }

    private static IReadOnlyList<(string Question, string Answer)> GetGuestHistory(string sessionId) =>
        GuestSessions.TryGetValue(sessionId, out var turns) ? turns.ToList() : [];

    private static void SaveGuestTurn(string sessionId, string question, string answer)
    {
        if (GuestSessions.Count > 200) GuestSessions.Clear();
        var list = GuestSessions.GetOrAdd(sessionId, _ => []);
        lock (list)
        {
            list.Add((question, answer));
            if (list.Count > 4) list.RemoveAt(0);
        }
    }

    private static List<KnowledgeChunk> SelectCitedChunks(List<RetrievedChunk> combined, string[]? citedIds)
    {
        var keys = citedIds?.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        var matched = combined
            .Where(r => keys.Contains(r.Chunk.ChunkKey) || (r.Chunk.ArticleNumber != null && keys.Contains(r.Chunk.ArticleNumber)))
            .Select(r => r.Chunk)
            .ToList();
        return matched.Count > 0 ? matched : combined.Take(4).Select(r => r.Chunk).ToList();
    }

    private static string BuildGuestFallbackAnswer(List<RetrievedChunk> roomChunks, List<RetrievedChunk> policyChunks, bool isRoomQuery)
    {
        var lines = new List<string>();
        if (isRoomQuery && roomChunks.Count > 0)
        {
            lines.Add("Một số khu trọ & phòng nổi bật hiện có:");
            lines.AddRange(roomChunks.Take(3).Select(r => $"• {r.Chunk.HeadingPath}: {r.Chunk.Content.Split('\n').Skip(1).FirstOrDefault() ?? r.Chunk.Content}"));
        }
        if (policyChunks.Count > 0)
        {
            lines.Add("Thông tin liên quan từ tài liệu các khu trọ:");
            lines.AddRange(policyChunks.Take(2).Select(p => $"• [{p.Chunk.DocumentTitle}] {(p.Chunk.Content.Length > 240 ? p.Chunk.Content[..240] + "…" : p.Chunk.Content)}"));
        }
        if (lines.Count == 0 && roomChunks.Count > 0)
        {
            lines.Add("Một số khu trọ & phòng đang mở:");
            lines.AddRange(roomChunks.Take(3).Select(r => $"• {r.Chunk.HeadingPath}: {r.Chunk.Content.Split('\n').Skip(1).FirstOrDefault() ?? r.Chunk.Content}"));
        }
        return string.Join("\n", lines);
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

    private static bool IsAskingOwnTenancyInfo(string normalized) =>
        normalized.Contains("o phong nao", StringComparison.Ordinal) ||
        normalized.Contains("phong cua toi", StringComparison.Ordinal) ||
        normalized.Contains("o tro nao", StringComparison.Ordinal) ||
        normalized.Contains("o chi nhanh nao", StringComparison.Ordinal) ||
        normalized.Contains("o co so nao", StringComparison.Ordinal) ||
        normalized.Contains("thue phong nao", StringComparison.Ordinal) ||
        normalized.Contains("hop dong cua toi", StringComparison.Ordinal) ||
        normalized.Contains("han hop dong", StringComparison.Ordinal) ||
        normalized.Contains("ngay ket thuc hop dong", StringComparison.Ordinal);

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
