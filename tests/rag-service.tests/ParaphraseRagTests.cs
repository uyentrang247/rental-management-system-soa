using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Models;
using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class ParaphraseRagTests : IDisposable
{
    private readonly string _dbPath;
    private readonly RagVectorStore _store;
    private readonly IConfiguration _config;

    public ParaphraseRagTests()
    {
        _dbPath = Path.Combine(Path.GetTempPath(), $"rag-paraphrase-test-{Guid.NewGuid():N}.db");
        _store = new RagVectorStore(_dbPath);
        _config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Rag:MinDenseThreshold"] = "0.35",
            ["Rag:MinSparseOverlap"] = "0.18"
        }).Build();

        var ingestion = new DocumentIngestionService(_store, new OfflineEmbedder(), _config);
        ingestion.IngestTextAsync(
            landlordId: 2,
            branchId: null,
            title: "Nội quy Nhà trọ Ánh Dương",
            category: "NOI_QUY",
            fileName: "noi-quy-anh-duong.md",
            content: """
                # Điều 2. Giờ giấc ra vào và an ninh
                Giờ đóng cổng chính là 23h00 và mở cổng lúc 05h00. Cư dân về trễ dùng thẻ từ hoặc báo bảo vệ.

                # Điều 3. Biểu giá điện, nước và gửi xe
                Tiền điện 3.500 VNĐ/kWh, tiền nước 18.000 VNĐ/m3. Phí gửi xe máy 80.000 VNĐ/xe/tháng; xe đạp miễn phí; sạc xe máy điện 120.000 VNĐ/xe/tháng.

                # Điều 4. Khách đến chơi, ngủ qua đêm và thú cưng
                Khách đến chơi ngủ qua đêm cần báo trước cho quản lý và xuất trình CCCD; miễn phí tối đa 2 đêm/tháng, từ đêm thứ 3 phụ thu 50.000 VNĐ/đêm.
                Không nuôi chó, mèo hoặc thú cưng gây tiếng ồn trong phòng.

                # Điều 5. Đặt cọc, gia hạn và trả phòng sớm
                Khách trả phòng cần báo trước tối thiểu 30 ngày để được hoàn trả 100% tiền cọc. Nếu tự ý trả phòng trước hạn hợp đồng sẽ không được hoàn lại tiền cọc.
                """,
            createdBy: "landlord2",
            accessScope: "LANDLORD_PRIVATE",
            effectiveDate: "2026-01-01").GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        try { if (File.Exists(_dbPath)) File.Delete(_dbPath); } catch { }
    }

    [Theory]
    [InlineData("ủa không phải 22h đóng cổng mới đúng à?", "23h00")]
    [InlineData("đi chơi khuya mấy giờ phải về?", "23h00")]
    [InlineData("tôi tưởng gửi xe miễn phí chứ?", "80.000")]
    [InlineData("mang mèo theo ở cùng được không?", "thú cưng")]
    [InlineData("không ở nữa dọn ra sớm có lấy lại cọc được không?", "tiền cọc")]
    [InlineData("người yêu qua ngủ lại có tốn tiền không?", "ngủ qua đêm")]
    public async Task ParaphraseAndTopicPushback_RetrieveExactPolicyEvidence(string question, string expectedEvidenceKeyword)
    {
        // Phải KHÔNG bị chặn bởi AI_BOUNDARY khi có chủ đề nội quy thật
        var route = QueryRouter.Route(question, null);
        Assert.Null(route.DirectReply);

        var retriever = new HybridRetriever(_store, new OfflineEmbedder(), _config);
        var (chunks, _) = await retriever.RetrieveMultiSourceAsync(route.EffectiveQuery, topK: 4);

        Assert.NotEmpty(chunks);
        Assert.Contains(chunks, c => c.Chunk.Content.Contains(expectedEvidenceKeyword, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("rồi mình nắm được rồi", "CHITCHAT_ACK")]
    [InlineData("vậy thôi nha cảm ơn", "CHITCHAT_ACK")]
    [InlineData("người thật hay AI vậy?", "AI_BOUNDARY")]
    [InlineData("ủa tôi tưởng là vậy chứ", "AI_BOUNDARY")]
    [InlineData("thật không đó", "AI_BOUNDARY")]
    public async Task SmallTalkAndTopiclessPushback_ReturnPoliteDirectReply(string question, string expectedIntent)
    {
        var retriever = new HybridRetriever(_store, new OfflineEmbedder(), _config);
        var controller = new QuestionsController(_store, retriever, new StubLlm(), new NullScopeResolver());

        var action = await controller.GuestAsk(new QuestionRequest(question), CancellationToken.None);
        var ok = Assert.IsType<OkObjectResult>(action.Result);
        var body = Assert.IsType<ApiResponse<QuestionAnswer>>(ok.Value);

        Assert.True(body.Success);
        Assert.Equal(expectedIntent, body.Data?.Verification?.Intent);
        Assert.NotEmpty(body.Data!.Answer);
    }

    private sealed class OfflineEmbedder : IEmbeddingClient
    {
        public string ModelName => "bge-m3";
        public Task<float[]?> EmbedAsync(string text, CancellationToken cancellationToken = default) => Task.FromResult<float[]?>(null);
        public Task<List<float[]?>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
            => Task.FromResult(texts.Select(_ => (float[]?)null).ToList());
    }

    private sealed class NullScopeResolver : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(long tenantUserId, string? bearerToken, long? requestedContractId, CancellationToken cancellationToken = default)
            => Task.FromResult(new TenantScope(tenantUserId, null, null, null));
    }

    private sealed class StubLlm : ILlmGenerator
    {
        public string ProviderName => "Stub";
        public bool IsConfigured => true;
        public Task<GroundedLlmResult> GenerateGroundedAsync(string question, IReadOnlyList<RetrievedChunk> chunks, IReadOnlyList<(string Question, string Answer)>? history, CancellationToken cancellationToken)
            => Task.FromResult(new GroundedLlmResult(true, "OK", [], []));
    }
}
