using System.Text.Json;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

/// <summary>
/// Bộ điều phối LLM đa nhà cung cấp (Strategy + Graceful Fallback):
/// - Llm:Provider = "Nvidia": NVIDIA Nemotron, fallback về Ollama nếu thiếu key hoặc lỗi.
/// - Llm:Provider = "Auto": Ưu tiên NVIDIA (nếu có key) -> Gemini (nếu có key) -> Ollama local (offline).
/// - Llm:Provider = "Gemini": Chỉ dùng Gemini API.
/// - Llm:Provider = "Ollama": Chỉ dùng Ollama local (100% offline).
/// </summary>
public class CompositeLlmClient(
    GeminiLlmClient gemini,
    OllamaClient ollama,
    IConfiguration configuration,
    ILogger<CompositeLlmClient> logger,
    NvidiaLlmClient? nvidia = null) : ILlmGenerator
{
    private string ConfiguredMode => (configuration["Llm:Provider"] ?? "Auto").Trim();

    public string ProviderName => ConfiguredMode.ToLowerInvariant() switch
    {
        "nvidia" => nvidia?.IsConfigured == true ? $"{nvidia.ProviderName} -> Fallback {ollama.ProviderName}" : ollama.ProviderName,
        "gemini" => gemini.ProviderName,
        "ollama" => ollama.ProviderName,
        _ => AutoProviderName()
    };

    public bool IsConfigured => nvidia?.IsConfigured == true || gemini.IsConfigured || ollama.IsConfigured;

    private string AutoProviderName()
    {
        var chain = new List<string>(3);
        if (nvidia?.IsConfigured == true) chain.Add(nvidia.ProviderName);
        if (gemini.IsConfigured) chain.Add(gemini.ProviderName);
        chain.Add(ollama.ProviderName);
        return chain.Count == 1 ? chain[0] : string.Join(" -> Fallback ", chain);
    }

    public async Task<GroundedLlmResult> GenerateGroundedAsync(
        string question,
        IReadOnlyList<RetrievedChunk> chunks,
        IReadOnlyList<(string Question, string Answer)>? history,
        CancellationToken cancellationToken)
    {
        var mode = ConfiguredMode.ToLowerInvariant();

        if (mode == "nvidia")
        {
            if (nvidia?.IsConfigured == true)
            {
                try { return await nvidia.GenerateGroundedAsync(question, chunks, history, cancellationToken); }
                catch (Exception ex) when ((ex is HttpRequestException or JsonException or NotSupportedException
                    or KeyNotFoundException or InvalidOperationException or FormatException or OperationCanceledException) && !cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning("NVIDIA inference failed ({FailureType}); using local Ollama.", ex.GetType().Name);
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return await ollama.GenerateGroundedAsync(question, chunks, history, cancellationToken);
        }

        if (mode == "ollama")
            return await ollama.GenerateGroundedAsync(question, chunks, history, cancellationToken);

        if (mode == "gemini")
            return await gemini.GenerateGroundedAsync(question, chunks, history, cancellationToken);

        // Auto mode: prefer NVIDIA (if configured) -> Gemini (if configured) -> Ollama local
        if (nvidia?.IsConfigured == true)
        {
            try
            {
                return await nvidia.GenerateGroundedAsync(question, chunks, history, cancellationToken);
            }
            catch (Exception ex) when ((ex is HttpRequestException or JsonException or NotSupportedException
                or KeyNotFoundException or InvalidOperationException or FormatException or OperationCanceledException) && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("NVIDIA inference failed ({FailureType}); trying next configured provider.", ex.GetType().Name);
            }
        }
        cancellationToken.ThrowIfCancellationRequested();

        if (gemini.IsConfigured)
        {
            try
            {
                return await gemini.GenerateGroundedAsync(question, chunks, history, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or KeyNotFoundException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Gemini API gặp sự cố ({Provider}); tự động chuyển dự phòng sang Ollama local.", gemini.ProviderName);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await ollama.GenerateGroundedAsync(question, chunks, history, cancellationToken);
    }
}
