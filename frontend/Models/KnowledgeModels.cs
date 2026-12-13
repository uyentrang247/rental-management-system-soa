using System;
using System.Collections.Generic;

namespace RentalManagement.Frontend.Models;

public class KnowledgePageViewModel
{
    public List<KnowledgeDocumentItem> Documents { get; set; } = [];
    public List<UnansweredQuestionView> UnansweredQuestions { get; set; } = [];
    public List<BranchViewModel> Branches { get; set; } = [];
    public RagStatsView? Stats { get; set; }
    public bool IsAdmin { get; set; }
    public string? Error { get; set; }
}

public record KnowledgeDocumentItem(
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

public record UnansweredQuestionView(
    long Id,
    string Question,
    string? RewrittenQuery,
    string Intent,
    double TopScore,
    int Feedback,
    DateTime CreatedAt);

public record RagStatsView(
    int ActiveDocuments,
    int ActiveChunks,
    int EmbeddedChunks,
    string EmbeddingModel,
    int TotalQuestions,
    int UnansweredOrDisliked);
