using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Models;
using RentalManagement.Services.Rag.Services;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class RagResponseCacheTests
{
    private static CachedRagAnswer SampleAnswer(string answer = "Cổng đóng lúc 23h30.") =>
        new(answer, [], ["Giá điện nước?"], 2.1, "may gio dong cua", "POLICY_QUERY");

    [Fact]
    public void SameScopeAndNormalizedQueryHitsCache()
    {
        var cache = new RagResponseCache();
        var normalized = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese("Mấy giờ đóng cửa?"));

        cache.Set(2, 1, normalized, SampleAnswer());

        var repeated = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese("may gio dong cua"));
        Assert.True(cache.TryGet(2, 1, repeated, out var hit));
        Assert.NotNull(hit);
        Assert.Equal("Cổng đóng lúc 23h30.", hit!.Answer);
    }

    [Fact]
    public void DifferentLandlordOrBranchNeverSharesCache()
    {
        var cache = new RagResponseCache();
        cache.Set(2, 1, "gia dien nuoc", SampleAnswer("Điện 3.500 VNĐ/kWh."));

        Assert.False(cache.TryGet(3, 1, "gia dien nuoc", out _));
        Assert.False(cache.TryGet(2, 2, "gia dien nuoc", out _));
        Assert.False(cache.TryGet(null, null, "gia dien nuoc", out _));
        Assert.True(cache.TryGet(2, 1, "gia dien nuoc", out var ownHit));
        Assert.Equal("Điện 3.500 VNĐ/kWh.", ownHit!.Answer);
    }

    [Fact]
    public void InvalidateLandlordAndGlobalClearsAffectedEntries()
    {
        var cache = new RagResponseCache();
        cache.Set(2, 1, "gio dong cua", SampleAnswer("23h30"));
        cache.Set(3, 4, "gio dong cua", SampleAnswer("24h00"));

        cache.Invalidate(2);
        Assert.False(cache.TryGet(2, 1, "gio dong cua", out _));
        Assert.True(cache.TryGet(3, 4, "gio dong cua", out _));

        cache.Invalidate(0);
        Assert.False(cache.TryGet(3, 4, "gio dong cua", out _));
    }

    [Fact]
    public async Task RepeatedStandaloneQueryInActiveSessionHitsCacheWithoutCallingLlmAgain()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"rag-cache-ctrl-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var store = new RagVectorStore(Path.Combine(tempDir, "rag.db"));
            var embedder = new FullRagPipelineTests.FakeEmbeddingClient();
            var config = new ConfigurationBuilder().Build();
            var ingestion = new DocumentIngestionService(store, embedder, config);
            var retriever = new HybridRetriever(store, embedder, config);
            var cache = new RagResponseCache();
            var llm = new CountingLlm("Giờ đóng cổng chính là 23h30 hàng ngày.");

            await ingestion.IngestTextAsync(
                2, 1, "Nội quy Chi nhánh 1", "NOI_QUY", "policy.md",
                "## Điều 2. Giờ giấc ra vào\nGiờ đóng cổng chính: 23h30 hàng ngày; mở cổng lúc 05h00 sáng hôm sau.",
                "TENANT_BRANCH", "chutro");

            // Simulate prior message in the same session so QueryRouter sees conversation history
            store.SaveChatMessage("sess-1", 3, 2, 1, "Tôi đang ở phòng nào?", null, "TENANCY_INFO", "Bạn ở phòng P102.", [], 1, true, 5);

            var controller = new QuestionsController(store, retriever, llm, new StubScopeResolver(3, 2, 1), cache)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                        [
                            new Claim(ClaimTypes.NameIdentifier, "3"),
                            new Claim(ClaimTypes.Role, "TENANT")
                        ], "TestAuth"))
                    }
                }
            };

            var first = await controller.Ask(new QuestionRequest("mấy giờ đóng cửa", "sess-1"), default);
            var second = await controller.Ask(new QuestionRequest("may gio dong cua?", "sess-1"), default);

            Assert.Equal(1, llm.Calls);
            Assert.NotNull(first.Value?.Data);
            Assert.NotNull(second.Value?.Data);
            Assert.Equal("CacheHit", second.Value!.Data!.Verification?.RetrievalMode);
            Assert.Equal(first.Value!.Data!.Answer, second.Value.Data.Answer);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private sealed class StubScopeResolver(long userId, long landlordId, long branchId) : ITenantScopeResolver
    {
        public Task<TenantScope> ResolveAsync(long tenantUserId, string? bearerToken, long? requestedContractId, CancellationToken cancellationToken) =>
            Task.FromResult(new TenantScope(userId, landlordId, branchId, 1, "HD-1", "P102", ScopeResolution.Resolved));
    }

    private sealed class CountingLlm(string answer) : ILlmGenerator
    {
        public int Calls { get; private set; }
        public string ProviderName => "CountingStub";
        public bool IsConfigured => true;

        public Task<GroundedLlmResult> GenerateGroundedAsync(
            string question,
            IReadOnlyList<RetrievedChunk> chunks,
            IReadOnlyList<(string Question, string Answer)>? history,
            CancellationToken cancellationToken)
        {
            Calls++;
            var cited = chunks.Count > 0 ? new[] { chunks[0].Chunk.ChunkKey } : [];
            return Task.FromResult(new GroundedLlmResult(true, answer, cited, []));
        }
    }
}
