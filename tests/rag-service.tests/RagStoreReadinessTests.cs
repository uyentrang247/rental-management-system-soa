using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Services;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace RentalManagement.Services.Rag.Tests;

public class RagStoreReadinessTests
{
    [Fact]
    public async Task BackfillEmbedsExistingActiveChunksWithoutReplacingDocuments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rag-backfill-{Guid.NewGuid():N}.db");
        try
        {
            var store = new RagVectorStore(path);
            var config = new ConfigurationBuilder().Build();
            var offline = new DocumentIngestionService(store, new OfflineEmbedding(), config);
            var original = await offline.IngestTextAsync(7, 3, "Nội quy", "NOI_QUY", "rules.md",
                "## Tiền điện\nGiá điện do chủ trọ công bố trong hợp đồng.", "LANDLORD_BRANCH", "test");
            Assert.Equal(0, store.GetReadinessStats("test-vector").EmbeddedChunks);

            var backfill = new DocumentIngestionService(store, new TestEmbedding(), config);
            Assert.Equal(original.ChunkCount, await backfill.BackfillMissingEmbeddingsAsync());
            Assert.Equal(0, await backfill.BackfillMissingEmbeddingsAsync());
            var stats = store.GetReadinessStats("test-vector");
            Assert.Equal(1, stats.ActiveDocuments);
            Assert.Equal(stats.ActiveChunks, stats.EmbeddedChunks);
            Assert.Equal(7, store.GetDocuments(7).Single().LandlordId);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
                if (File.Exists(file)) File.Delete(file);
        }
    }

    [Theory]
    [InlineData("hdon thang nay", "hoa don thang nay")]
    [InlineData("nt co ql ko", "nha tro co quan ly khong")]
    public void CommonAbbreviationsAreExpanded(string question, string expected)
    {
        Assert.Equal(expected, QueryRouter.NormalizeColloquial(question));
    }

    private sealed class OfflineEmbedding : IEmbeddingClient
    {
        public string ModelName => "test-vector";
        public Task<float[]?> EmbedAsync(string text, CancellationToken cancellationToken = default) => Task.FromResult<float[]?>(null);
        public Task<List<float[]?>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default) =>
            Task.FromResult(texts.Select(_ => (float[]?)null).ToList());
    }

    private sealed class TestEmbedding : IEmbeddingClient
    {
        public string ModelName => "test-vector";
        public Task<float[]?> EmbedAsync(string text, CancellationToken cancellationToken = default) => Task.FromResult<float[]?>([1f, 0f]);
        public Task<List<float[]?>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default) =>
            Task.FromResult(texts.Select(_ => (float[]?)new float[] { 1f, 0f }).ToList());
    }

    [Fact]
    public void ReadinessProbeDoesNotBlockChatHistoryWrite()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rag-health-write-{Guid.NewGuid():N}.db");
        try
        {
            var store = new RagVectorStore(path);
            store.GetReadinessStats("bge-m3");
            var id = store.SaveChatMessage("test", 1, 2, 3, "Câu hỏi", null,
                "POLICY", "Câu trả lời", [], 1, true, 1);
            Assert.True(id > 0);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
                if (File.Exists(file)) File.Delete(file);
        }
    }
}
