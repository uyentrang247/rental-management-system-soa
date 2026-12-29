using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

public interface ILlmGenerator
{
    string ProviderName { get; }
    bool IsConfigured { get; }

    Task<GroundedLlmResult> GenerateGroundedAsync(
        string question,
        IReadOnlyList<RetrievedChunk> chunks,
        IReadOnlyList<(string Question, string Answer)>? history,
        CancellationToken cancellationToken);
}
