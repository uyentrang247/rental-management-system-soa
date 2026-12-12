using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RentalManagement.Services.Rag.Services;

public interface IEmbeddingClient
{
    string ModelName { get; }
    Task<float[]?> EmbedAsync(string text, CancellationToken cancellationToken = default);
    Task<List<float[]?>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default);
}

/// <summary>
/// Gọi Ollama /api/embed với mô hình đa ngôn ngữ hỗ trợ tiếng Việt (mặc định: bge-m3, 1024 chiều).
/// Ghi nhận phiên bản model để tránh Embedding Drift. Có cache in-memory cho câu hỏi lặp lại và fallback BM25 nếu Ollama chưa sẵn sàng.
/// </summary>
public class OllamaEmbeddingClient(HttpClient client, IConfiguration configuration, ILogger<OllamaEmbeddingClient> logger)
    : IEmbeddingClient
{
    private static readonly ConcurrentDictionary<string, float[]> QueryCache = new(StringComparer.OrdinalIgnoreCase);

    public string ModelName => configuration["Ollama:EmbeddingModel"] ?? "bge-m3";

    public async Task<float[]?> EmbedAsync(string text, CancellationToken cancellationToken = default)
    {
        var key = $"{ModelName}:{text.Trim()}";
        if (QueryCache.TryGetValue(key, out var cached))
            return cached;

        var results = await EmbedBatchAsync([text], cancellationToken);
        var vec = results.Count > 0 ? results[0] : null;
        if (vec is not null)
        {
            if (QueryCache.Count > 500) QueryCache.Clear();
            QueryCache[key] = vec;
        }
        return vec;
    }

    public async Task<List<float[]?>> EmbedBatchAsync(IReadOnlyList<string> texts, CancellationToken cancellationToken = default)
    {
        if (texts.Count == 0)
            return [];

        try
        {
            var payload = new
            {
                model = ModelName,
                input = texts,
                keep_alive = "30m"
            };

            using var response = await client.PostAsJsonAsync("/api/embed", payload, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Ollama /api/embed trả mã {StatusCode} cho model {Model}. Chuyển sang fallback BM25.",
                    (int)response.StatusCode, ModelName);
                return texts.Select(_ => (float[]?)null).ToList();
            }

            var result = await response.Content.ReadFromJsonAsync<OllamaEmbedResponse>(cancellationToken: cancellationToken);
            if (result?.Embeddings is null || result.Embeddings.Count != texts.Count)
            {
                logger.LogWarning("Ollama /api/embed trả kết quả không khớp số lượng chunk.");
                return texts.Select(_ => (float[]?)null).ToList();
            }

            return result.Embeddings.Select(v => v is { Length: > 0 } ? NormalizeL2(v) : null).ToList();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Không kết nối được Ollama Embedding ({Model}). Hệ thống vẫn hoạt động với Sparse BM25.", ModelName);
            return texts.Select(_ => (float[]?)null).ToList();
        }
    }

    public static float[] NormalizeL2(float[] vector)
    {
        double sumSq = 0;
        for (int i = 0; i < vector.Length; i++)
            sumSq += (double)vector[i] * vector[i];

        if (sumSq <= 1e-12)
            return vector;

        var norm = (float)Math.Sqrt(sumSq);
        var normalized = new float[vector.Length];
        for (int i = 0; i < vector.Length; i++)
            normalized[i] = vector[i] / norm;
        return normalized;
    }

    public static double CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0)
            return 0;

        double dot = 0, normA = 0, normB = 0;
        for (int i = 0; i < a.Length; i++)
        {
            dot += (double)a[i] * b[i];
            normA += (double)a[i] * a[i];
            normB += (double)b[i] * b[i];
        }

        if (normA <= 1e-12 || normB <= 1e-12)
            return 0;

        return dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
    }

    private sealed class OllamaEmbedResponse
    {
        [JsonPropertyName("embeddings")]
        public List<float[]>? Embeddings { get; set; }
    }
}
