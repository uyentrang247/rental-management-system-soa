using System.ComponentModel.DataAnnotations;

namespace RentalManagement.Services.Rag.Models;

public enum ChunkingStrategy
{
    FixedSize,
    Recursive,
    StructureAware
}

public enum RetrievalMode
{
    SparseBm25,
    DenseVector,
    HybridRrf
}

public record KnowledgeDocument(
    long Id,
    long LandlordId,
    long? BranchId,
    string Title,
    string Category,
    string FileName,
    int Version,
    string EffectiveDate,
    string Status,
    string AccessScope,
    string ChunkingStrategyName,
    int ChunkCount,
    string EmbeddingModel,
    int EmbeddingDimension,
    string CreatedBy,
    DateTime CreatedAt);

public record KnowledgeChunk(
    long Id,
    string ChunkKey,
    long DocumentId,
    long LandlordId,
    long? BranchId,
    string Category,
    string DocumentTitle,
    string FileName,
    string HeadingPath,
    string? ArticleNumber,
    int? PageNumber,
    int ChunkIndex,
    string Content,
    string NormalizedContent,
    string ParentContent,
    int TokenCount,
    string EmbeddingModel,
    int EmbeddingDimension,
    float[]? Embedding,
    bool IsActive);

public record ChunkDraft(
    string HeadingPath,
    string? ArticleNumber,
    int? PageNumber,
    int ChunkIndex,
    string Content,
    string ParentContent,
    int TokenCount);

public record RetrievedChunk(
    KnowledgeChunk Chunk,
    double FinalScore,
    double SparseScore,
    double DenseScore,
    double RrfScore,
    int? SparseRank,
    int? DenseRank);

public record SourceCitation(
    string Id,
    string Title,
    string? DocumentTitle = null,
    string? HeadingPath = null,
    int? PageNumber = null,
    string? Excerpt = null,
    double Score = 0);

public record VerificationInfo(
    bool Grounded,
    bool NumericCheckPassed,
    string RetrievalMode,
    double TopScore,
    string? RewrittenQuery,
    string Intent);

public record AskRequest(
    [Required, StringLength(500)] string Question,
    string? SessionId = null,
    long? ContractId = null);

public record AskResponse(
    string Answer,
    SourceCitation[] Sources,
    string SessionId,
    long? MessageId = null,
    string[]? FollowUpSuggestions = null,
    VerificationInfo? Verification = null);

public record FeedbackRequest(
    long MessageId,
    int Rating);

public record ChatHistoryItem(
    long Id,
    string SessionId,
    string Question,
    string Answer,
    SourceCitation[] Sources,
    int Feedback,
    DateTime CreatedAt);

public record UploadTextDocumentRequest(
    [Required, StringLength(200)] string Title,
    [Required, StringLength(100000)] string Content,
    string? Category = "NOI_QUY",
    long? BranchId = null,
    string? EffectiveDate = null,
    string? FileName = null);

public record UnansweredQuestionItem(
    long Id,
    string Question,
    string? RewrittenQuery,
    string Intent,
    double TopScore,
    int Feedback,
    DateTime CreatedAt);

public record RagStatsSummary(
    int ActiveDocuments,
    int ActiveChunks,
    int EmbeddedChunks,
    string EmbeddingModel,
    int TotalQuestions,
    int UnansweredOrDisliked);

public enum ScopeResolution { Resolved, NoActiveContract, Unavailable, Unauthorized, Forbidden, ContractNotFound, Ambiguous }

public record TenantScope(
    long TenantUserId,
    long? LandlordId,
    long? BranchId,
    long? ContractId,
    string? RoomCode = null,
    string? ContractCode = null,
    ScopeResolution Resolution = ScopeResolution.Resolved,
    DateTime? StartDate = null,
    DateTime? EndDate = null);
