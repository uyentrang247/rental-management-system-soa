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
        if (store.CountActiveDocuments() > 0)
            return;

        var faqPath = Path.Combine(knowledgeDir, "faq-demo.md");
        if (File.Exists(faqPath))
        {
            await IngestTextAsync(
                landlordId: 0,
                branchId: null,
                title: "Hướng dẫn sử dụng Cổng Khách Thuê (FAQ)",
                category: "HUONG_DAN_HE_THONG",
                fileName: "faq-demo.md",
                content: await File.ReadAllTextAsync(faqPath, cancellationToken),
                accessScope: "SYSTEM_PUBLIC",
                createdBy: "system",
                effectiveDate: "2026-01-01",
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);
        }

        var policyAnhDuongAdv = Path.Combine(knowledgeDir, "noi-quy-nha-tro-mau.md");
        if (File.Exists(policyAnhDuongAdv))
        {
            await IngestTextAsync(
                landlordId: 2,
                branchId: 1,
                title: "Nội quy & Chính sách Nhà trọ Ánh Dương - Cơ sở An Dương Vương (2026)",
                category: "NOI_QUY",
                fileName: "noi-quy-nha-tro-mau.md",
                content: await File.ReadAllTextAsync(policyAnhDuongAdv, cancellationToken),
                accessScope: "LANDLORD_BRANCH",
                createdBy: "chutro",
                effectiveDate: "2026-01-01",
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);
        }

        var policyAnhDuongNgoMay = Path.Combine(knowledgeDir, "noi-quy-anh-duong-ngo-may.md");
        if (File.Exists(policyAnhDuongNgoMay))
        {
            await IngestTextAsync(
                landlordId: 2,
                branchId: 2,
                title: "Nội quy & Chính sách Nhà trọ Ánh Dương - Cơ sở Ngô Mây (2026)",
                category: "NOI_QUY",
                fileName: "noi-quy-anh-duong-ngo-may.md",
                content: await File.ReadAllTextAsync(policyAnhDuongNgoMay, cancellationToken),
                accessScope: "LANDLORD_BRANCH",
                createdBy: "chutro",
                effectiveDate: "2026-01-01",
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);
        }

        var policyBinhMinh = Path.Combine(knowledgeDir, "noi-quy-binh-minh-ghenh-rang.md");
        if (File.Exists(policyBinhMinh))
        {
            await IngestTextAsync(
                landlordId: 4,
                branchId: 3,
                title: "Nội quy & Chính sách Nhà trọ Bình Minh - Cơ sở Ghềnh Ráng (2026)",
                category: "NOI_QUY",
                fileName: "noi-quy-binh-minh-ghenh-rang.md",
                content: await File.ReadAllTextAsync(policyBinhMinh, cancellationToken),
                accessScope: "LANDLORD_BRANCH",
                createdBy: "chutro2",
                effectiveDate: "2026-01-01",
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);
        }

        var policyHoaSen = Path.Combine(knowledgeDir, "noi-quy-hoa-sen-xuan-dieu.md");
        if (File.Exists(policyHoaSen))
        {
            await IngestTextAsync(
                landlordId: 7,
                branchId: 4,
                title: "Nội quy & Chính sách Khu trọ Cao cấp Hoa Sen - Cơ sở Xuân Diệu (2026)",
                category: "NOI_QUY",
                fileName: "noi-quy-hoa-sen-xuan-dieu.md",
                content: await File.ReadAllTextAsync(policyHoaSen, cancellationToken),
                accessScope: "LANDLORD_BRANCH",
                createdBy: "chutro3",
                effectiveDate: "2026-01-01",
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);
        }
    }
}
