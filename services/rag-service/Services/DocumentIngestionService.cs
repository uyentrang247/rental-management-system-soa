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

    public async Task<int> BackfillMissingEmbeddingsAsync(CancellationToken cancellationToken = default)
    {
        var chunks = store.GetChunksNeedingEmbedding(embeddingClient.ModelName, 64);
        var updated = 0;
        foreach (var batch in chunks.Chunk(8))
        {
            var vectors = await embeddingClient.EmbedBatchAsync(batch.Select(c => c.Content).ToList(), cancellationToken);
            for (var i = 0; i < batch.Length && i < vectors.Count; i++)
            {
                if (vectors[i] is not { Length: > 0 } vector) continue;
                store.UpdateChunkEmbedding(batch[i].Id, embeddingClient.ModelName, vector);
                updated++;
            }
        }
        return updated;
    }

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

    public async Task SeedDefaultKnowledgeIfEmptyAsync(string knowledgeDir, CancellationToken cancellationToken = default, bool includeDemoPolicies = false)
    {
        // Seed missing documents only; never overwrite an uploaded or migrated policy.
        var active = store.GetDocuments(null);
        bool Exists(string file, long owner, long? branch) => active.Any(d =>
            d.FileName == file && d.LandlordId == owner && d.BranchId == branch);

        var faqPath = Path.Combine(knowledgeDir, "huong-dan-cong-khach-thue.md");
        var currentFaq = active.FirstOrDefault(d => d.FileName == "huong-dan-cong-khach-thue.md" &&
            d.LandlordId == 0 && d.BranchId is null && d.CreatedBy == "system" && d.AccessScope == "SYSTEM_PUBLIC");
        var faqContent = File.Exists(faqPath) ? DocumentExtractor.CleanText(await File.ReadAllTextAsync(faqPath, cancellationToken)) : null;
        if (faqContent is not null && (currentFaq is null && !Exists("huong-dan-cong-khach-thue.md", 0, null) ||
            currentFaq is not null && !store.HasDocumentContent(currentFaq.Id, faqContent)))
        {
            await IngestTextAsync(
                landlordId: 0,
                branchId: null,
                title: "Hướng dẫn sử dụng Cổng Khách Thuê (FAQ)",
                category: "HUONG_DAN_HE_THONG",
                fileName: "huong-dan-cong-khach-thue.md",
                content: faqContent,
                accessScope: "SYSTEM_PUBLIC",
                createdBy: "system",
                effectiveDate: "2026-01-01",
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);
        }

        // Retire only the old system-owned FAQ after the replacement has been stored.
        // Uploaded documents must never be removed by startup seeding.
        var legacyFaq = active.FirstOrDefault(d => d.FileName == "faq-demo.md" &&
            d.LandlordId == 0 && d.AccessScope == "SYSTEM_PUBLIC" && d.CreatedBy == "system");
        if (legacyFaq is not null && store.GetDocuments(null).Any(d =>
            d.FileName == "huong-dan-cong-khach-thue.md" && d.LandlordId == 0))
            store.DeleteDocument(legacyFaq.Id, null);

        if (!includeDemoPolicies) return;

        // These are the team's fresh-demo IDs, configurable for installations with existing accounts.
        var anhDuong = configuration.GetValue("Rag:DemoLandlordIds:chutro", 2L);
        var binhMinh = configuration.GetValue("Rag:DemoLandlordIds:chutro2", 4L);
        var hoaSen = configuration.GetValue("Rag:DemoLandlordIds:chutro3", 7L);
        if (anhDuong <= 0 || binhMinh <= 0 || hoaSen <= 0 || new[] { anhDuong, binhMinh, hoaSen }.Distinct().Count() != 3)
            throw new InvalidDataException("Demo landlord IDs must be positive and distinct.");

        var policyAnhDuongAdv = Path.Combine(knowledgeDir, "noi-quy-nha-tro-mau.md");
        if (File.Exists(policyAnhDuongAdv) && !Exists("noi-quy-nha-tro-mau.md", anhDuong, null))
        {
            await IngestTextAsync(
                landlordId: anhDuong,
                branchId: null,
                title: "Nội quy & Chính sách Chuỗi Nhà trọ Ánh Dương (Mặc định toàn chuỗi 2026)",
                category: "NOI_QUY",
                fileName: "noi-quy-nha-tro-mau.md",
                content: await File.ReadAllTextAsync(policyAnhDuongAdv, cancellationToken),
                accessScope: "LANDLORD_ALL",
                createdBy: "chutro",
                effectiveDate: "2026-01-01",
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);
        }

        var policyAnhDuongNgoMay = Path.Combine(knowledgeDir, "noi-quy-anh-duong-ngo-may.md");
        if (File.Exists(policyAnhDuongNgoMay) && !Exists("noi-quy-anh-duong-ngo-may.md", anhDuong, 2))
        {
            await IngestTextAsync(
                landlordId: anhDuong,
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
        if (File.Exists(policyBinhMinh) && !Exists("noi-quy-binh-minh-ghenh-rang.md", binhMinh, null))
        {
            await IngestTextAsync(
                landlordId: binhMinh,
                branchId: null,
                title: "Nội quy & Chính sách Nhà trọ Bình Minh (Toàn chuỗi 2026)",
                category: "NOI_QUY",
                fileName: "noi-quy-binh-minh-ghenh-rang.md",
                content: await File.ReadAllTextAsync(policyBinhMinh, cancellationToken),
                accessScope: "LANDLORD_ALL",
                createdBy: "chutro2",
                effectiveDate: "2026-01-01",
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);
        }

        var policyHoaSen = Path.Combine(knowledgeDir, "noi-quy-hoa-sen-xuan-dieu.md");
        if (File.Exists(policyHoaSen) && !Exists("noi-quy-hoa-sen-xuan-dieu.md", hoaSen, null))
        {
            await IngestTextAsync(
                landlordId: hoaSen,
                branchId: null,
                title: "Nội quy & Chính sách Khu trọ Cao cấp Hoa Sen (Toàn chuỗi 2026)",
                category: "NOI_QUY",
                fileName: "noi-quy-hoa-sen-xuan-dieu.md",
                content: await File.ReadAllTextAsync(policyHoaSen, cancellationToken),
                accessScope: "LANDLORD_ALL",
                createdBy: "chutro3",
                effectiveDate: "2026-01-01",
                strategy: ChunkingStrategy.StructureAware,
                cancellationToken: cancellationToken);
        }
    }
}
