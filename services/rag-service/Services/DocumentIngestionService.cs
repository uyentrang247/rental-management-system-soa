using System.Globalization;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

public class DocumentIngestionService(
    RagVectorStore store,
    IEmbeddingClient embeddingClient,
    IConfiguration configuration)
{
    private int MaxTokens => configuration.GetValue("Rag:ChunkMaxTokens", 320);
    private double OverlapRatio => configuration.GetValue("Rag:ChunkOverlapRatio", 0.15);

    public async Task<KnowledgeDocument> IngestTextAsync(
        long landlordId,
        long? branchId,
        string title,
        string category,
        string fileName,
        string content,
        string accessScope,
        string createdBy,
        string? effectiveDate = null,
        ChunkingStrategy strategy = ChunkingStrategy.StructureAware,
        CancellationToken cancellationToken = default)
    {
        var cleaned = DocumentExtractor.CleanText(content);
        if (string.IsNullOrWhiteSpace(cleaned))
            throw new InvalidDataException("Nội dung tài liệu trống sau khi trích xuất.");

        var drafts = TextChunker.Chunk(cleaned, title, strategy, MaxTokens, OverlapRatio);
        if (drafts.Count == 0)
            throw new InvalidDataException("Không thể chia đoạn từ nội dung tài liệu.");

        // Theo nguyên tắc Slide 12: chỉ embed nội dung ngữ nghĩa (HeadingPath + Content), không nhồi metadata quản trị
        var textsToEmbed = drafts.Select(d => d.Content).ToList();
        var embeddings = await embeddingClient.EmbedBatchAsync(textsToEmbed, cancellationToken);

        var dateStr = string.IsNullOrWhiteSpace(effectiveDate)
            ? DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : effectiveDate.Trim();

        return store.SaveDocumentWithChunks(
            landlordId: landlordId,
            branchId: branchId,
            title: title.Trim(),
            category: string.IsNullOrWhiteSpace(category) ? "NOI_QUY" : category.Trim().ToUpperInvariant(),
            fileName: string.IsNullOrWhiteSpace(fileName) ? $"{title.Trim()}.md" : fileName.Trim(),
            effectiveDate: dateStr,
            accessScope: accessScope,
            strategy: strategy,
            rawContent: cleaned,
            createdBy: createdBy,
            drafts: drafts,
            embeddings: embeddings,
            embeddingModel: embeddingClient.ModelName);
    }

    public async Task<KnowledgeDocument> IngestFileAsync(
        long landlordId,
        long? branchId,
        string title,
        string category,
        string fileName,
        Stream fileStream,
        string accessScope,
        string createdBy,
        string? effectiveDate = null,
        CancellationToken cancellationToken = default)
    {
        if (!DocumentExtractor.IsSupportedExtension(fileName))
            throw new NotSupportedException("Chỉ hỗ trợ tệp .md, .txt, .docx, .pdf.");

        var text = DocumentExtractor.ExtractText(fileStream, fileName);
        return await IngestTextAsync(
            landlordId, branchId, title, category, fileName, text, accessScope, createdBy, effectiveDate,
            ChunkingStrategy.StructureAware, cancellationToken);
    }

    public async Task SeedDefaultKnowledgeIfEmptyAsync(string knowledgeDir, CancellationToken cancellationToken = default)
    {
        // Only the system guide is universally applicable. Property policies must be
        // uploaded with verified ownership; database IDs differ between installations.
        if (store.GetDocuments(null).Any(d => d.FileName == "faq-demo.md" && d.AccessScope == "SYSTEM_PUBLIC"))
            return;

        var faqPath = Path.Combine(knowledgeDir, "faq-demo.md");
        if (File.Exists(faqPath))
        {
            await IngestTextAsync(0, null, "Hướng dẫn sử dụng Cổng Khách Thuê (FAQ)",
                "HUONG_DAN_HE_THONG", "faq-demo.md",
                await File.ReadAllTextAsync(faqPath, cancellationToken), "SYSTEM_PUBLIC", "system",
                "2026-01-01", ChunkingStrategy.StructureAware, cancellationToken);
        }
    }
}
