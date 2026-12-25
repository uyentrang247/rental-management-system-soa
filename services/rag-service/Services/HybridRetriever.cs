using System.Text.RegularExpressions;
using RentalManagement.Services.Rag.Data;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

/// <summary>
/// Cài đặt 3 chế độ Retrieval chuẩn theo bài giảng:
/// - SparseBm25: SQLite FTS5 BM25 (mạnh với mã số, giá tiền, từ khóa chính xác).
/// - DenseVector: Cosine Similarity trên vector embedding bge-m3 (mạnh với đồng nghĩa ngữ nghĩa tiếng Việt).
/// - HybridRrf: Kết hợp song song Dense + Sparse bằng Reciprocal Rank Fusion (k=60) + Reranking nhẹ + Threshold Gate.
/// </summary>
public class HybridRetriever(RagVectorStore store, IEmbeddingClient embeddingClient, IConfiguration configuration)
{
    private const int RrfK = 60;
    private static readonly HashSet<string> StopWords = new(
        "toi ban em minh cho cua thi bi o dau lam sao gi nao muon hay trong la va co lai roi a nhe nha khong duoc khong bao nhieu vay the".Split(' '));

    // Chuẩn hóa từ đồng nghĩa đời thường của khách thuê sang thuật ngữ trung lập trong nội quy (không hardcode số liệu riêng của 1 nhà trọ)
    private static readonly (string Colloquial, string Canonical)[] DomainSynonyms =
    [
        ("dong cua", "dong cong gio giac ra vao"),
        ("mo cua", "mo cong gio giac ra vao"),
        ("ve tre", "dong cong gio giac the tu van tay bao ve"),
        ("ve muon", "dong cong gio giac the tu van tay bao ve"),
        ("ve khuya", "dong cong gio giac"),
        ("o chung", "o ghep so nguoi toi da cccd"),
        ("o cung", "o ghep khach den choi ngu qua dem so nguoi toi da cccd phu thu"),
        ("nguoi than", "khach den choi ngu qua dem bao truoc cccd phu thu"),
        ("them nguoi", "o ghep so nguoi toi da cccd"),
        ("ban o lai", "khach den choi ngu qua dem phu thu"),
        ("ban ngu lai", "khach den choi ngu qua dem phu thu"),
        ("ngu nho", "khach den choi ngu qua dem phu thu"),
        ("ngu lai", "khach den choi ngu qua dem phu thu"),
        ("tien nha", "tien phong hoa don thanh toan"),
        ("dong tien", "thanh toan hoa don vietqr han thanh toan"),
        ("tra tien", "thanh toan hoa don vietqr han thanh toan"),
        ("tra thieu", "cham thanh toan qua han hoa don phat"),
        ("no duoc", "cham thanh toan qua han hoa don phat"),
        ("no tien", "cham thanh toan qua han hoa don phat"),
        ("dong tre", "cham thanh toan qua han hoa don phat"),
        ("dong cham", "cham thanh toan qua han hoa don phat"),
        ("1 so dien", "tien dien sinh hoat kwh"),
        ("1 ky dien", "tien dien sinh hoat kwh"),
        ("1 khoi nuoc", "tien nuoc sinh hoat m3 khoan"),
        ("nuoc uong", "dat nuoc uong binh 20l"),
        ("binh nuoc", "dat nuoc uong binh 20l"),
        ("sua do", "bao hong sua chua thiet bi"),
        ("hu do", "bao hong sua chua thiet bi"),
        ("hong may lanh", "bao hong sua chua thiet bi"),
        ("cho meo", "thu cung cho meo vat nuoi"),
        ("nuoi cho", "thu cung cho meo vat nuoi"),
        ("nuoi meo", "thu cung cho meo vat nuoi"),
        ("nuoi ca", "thu cung ca canh vat nuoi"),
        ("de xe", "gui xe may xe dap sac xe"),
        ("giu xe", "gui xe may xe dap sac xe"),
        ("mat the", "the tu lam lai the"),
        ("mat chia khoa", "the tu chia khoa lam lai"),
        ("lay lai coc", "hoan tra tien coc tra phong bao truoc"),
        ("hoan coc", "hoan tra tien coc tra phong bao truoc"),
        ("mat coc", "tra phong truoc han khong duoc hoan lai tien coc"),
        ("bo coc", "dat coc giu cho khong hoan coc"),
        ("giat do", "giat say may giat chung"),
        ("goi ai", "hotline quan ly khan cap"),
        ("so chu tro", "hotline quan ly lien he"),
        ("so dien thoai chu tro", "hotline quan ly lien he"),
        ("so dien thoai", "hotline quan ly lien he"),
        ("o cho nao", "dia chi chi nhanh"),
        ("dang ky phong", "thue phong giu cho 24h quy trinh hop dong"),
        ("dat phong", "giu cho 24h dang ky cho waitlist"),
        ("thue tro", "quy trinh thue phong giu cho 24h dat coc hop dong"),
        ("tim tro", "ban do phong trong gia re gan truong"),
        ("tai khoan", "dang nhap quen mat khau cap tai khoan hop dong"),
        ("so sanh", "gia dien gia nuoc gio dong cong tien coc chi nhanh"),
        ("sinh vien", "dai hoc quy nhon fpt gia re phong trong"),
        ("mang meo", "thu cung cho meo vat nuoi"),
        ("mang cho", "thu cung cho meo vat nuoi"),
        ("nuoi pet", "thu cung cho meo vat nuoi"),
        ("gio ve", "dong cong mo cong gio giac"),
        ("phai ve", "dong cong mo cong gio giac"),
        ("khong o nua", "tra phong thanh ly hoan tra tien coc bao truoc"),
        ("don ra", "tra phong thanh ly hoan tra tien coc bao truoc"),
        ("chuyen di", "tra phong thanh ly hoan tra tien coc bao truoc"),
        ("nguoi yeu", "khach den choi ngu qua dem bao truoc phu thu"),
        ("bo me", "khach den choi ngu qua dem bao truoc phu thu"),
        ("mien phi", "mien phi phi dich vu gui xe"),
        ("o tiep", "gia han hop dong")
    ];

    private double MinDenseThreshold => configuration.GetValue("Rag:MinDenseThreshold", 0.38);
    private double MinSparseOverlap => configuration.GetValue("Rag:MinSparseOverlap", 0.18);

    public Task<(List<RetrievedChunk> Results, string EffectiveMode)> RetrieveAsync(
        string query,
        long? landlordId,
        long? branchId,
        int topK = 4,
        int candidatePool = 15,
        RetrievalMode mode = RetrievalMode.HybridRrf,
        CancellationToken cancellationToken = default)
    {
        var accessible = store.GetAccessibleChunks(landlordId, branchId);
        return RetrieveFromPoolAsync(accessible, query, branchId, topK, candidatePool, mode, diversifyByDocument: false, cancellationToken);
    }

    /// <summary>
    /// Truy xuất đa nguồn trên toàn bộ tài liệu đang ACTIVE của tất cả các khu trọ (dành cho Chatbot Guest).
    /// Ưu tiên đa dạng nguồn tài liệu để LLM so sánh & tư vấn nhiều khu trọ khác nhau.
    /// </summary>
    public Task<(List<RetrievedChunk> Results, string EffectiveMode)> RetrieveMultiSourceAsync(
        string query,
        int topK = 6,
        int candidatePool = 20,
        RetrievalMode mode = RetrievalMode.HybridRrf,
        CancellationToken cancellationToken = default)
    {
        var accessible = store.GetAllActiveChunks();
        return RetrieveFromPoolAsync(accessible, query, null, topK, candidatePool, mode, diversifyByDocument: true, cancellationToken);
    }

    private async Task<(List<RetrievedChunk> Results, string EffectiveMode)> RetrieveFromPoolAsync(
        List<KnowledgeChunk> accessible,
        string query,
        long? branchId,
        int topK,
        int candidatePool,
        RetrievalMode mode,
        bool diversifyByDocument,
        CancellationToken cancellationToken)
    {
        if (accessible.Count == 0)
            return ([], mode.ToString());

        var normalizedQuery = ExpandDomainSynonyms(QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(query)));
        var queryTerms = ExtractTerms(normalizedQuery);
        var allowedIds = accessible.Select(c => c.Id).ToHashSet();

        // 1. Sparse Retrieval (BM25 via SQLite FTS5 + lexical fallback)
        var sparseScores = new Dictionary<long, double>();
        if (mode is RetrievalMode.SparseBm25 or RetrievalMode.HybridRrf)
        {
            sparseScores = store.SearchBm25(normalizedQuery, allowedIds, candidatePool * 2);

            // Supplement with exact term/number overlap for Vietnamese diacritic-insensitive precision
            foreach (var chunk in accessible)
            {
                var lex = ComputeLexicalScore(normalizedQuery, queryTerms, chunk);
                if (lex > 0)
                {
                    sparseScores[chunk.Id] = sparseScores.TryGetValue(chunk.Id, out var bm)
                        ? bm + lex * 1.5
                        : lex;
                }
            }
        }

        // 2. Dense Retrieval (Cosine Similarity on bge-m3 embeddings, anti-drift model check)
        var denseScores = new Dictionary<long, double>();
        bool usedDense = false;
        if (mode is RetrievalMode.DenseVector or RetrievalMode.HybridRrf)
        {
            var embeddedChunks = accessible
                .Where(c => c.Embedding is { Length: > 0 } &&
                            string.Equals(c.EmbeddingModel, embeddingClient.ModelName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (embeddedChunks.Count > 0)
            {
                // Nếu câu hỏi chứa viết tắt/từ lóng ("sdt", "ko", "dc", "bn"), bổ sung bản đã chuẩn hóa để Embedding hiểu chính xác hơn
                var rawNorm = TextChunker.NormalizeVietnamese(query);
                var queryForEmbed = string.Equals(rawNorm, normalizedQuery, StringComparison.Ordinal)
                    ? query
                    : $"{query} ({normalizedQuery})";
                var queryVector = await embeddingClient.EmbedAsync(queryForEmbed, cancellationToken);
                if (queryVector is { Length: > 0 })
                {
                    usedDense = true;
                    foreach (var chunk in embeddedChunks)
                    {
                        if (chunk.Embedding!.Length == queryVector.Length)
                        {
                            var cos = OllamaEmbeddingClient.CosineSimilarity(queryVector, chunk.Embedding);
                            if (cos > 0)
                                denseScores[chunk.Id] = cos;
                        }
                    }
                }
            }
        }

        var effectiveMode = mode switch
        {
            RetrievalMode.DenseVector when !usedDense => "SparseFallback(NoEmbedding)",
            RetrievalMode.HybridRrf when !usedDense => "SparseBm25(EmbeddingOffline)",
            _ => mode.ToString()
        };

        // 3. Rank lists for RRF (Slide 33: KHÔNG cộng trực tiếp cosine và BM25 vì khác thang điểm!)
        var sparseRanking = sparseScores
            .OrderByDescending(kv => kv.Value)
            .Take(candidatePool * 2)
            .Select((kv, idx) => (kv.Key, Rank: idx + 1))
            .ToDictionary(x => x.Key, x => x.Rank);

        var denseRanking = denseScores
            .OrderByDescending(kv => kv.Value)
            .Take(candidatePool * 2)
            .Select((kv, idx) => (kv.Key, Rank: idx + 1))
            .ToDictionary(x => x.Key, x => x.Rank);

        var candidateIds = new HashSet<long>();
        foreach (var id in sparseRanking.Keys) candidateIds.Add(id);
        foreach (var id in denseRanking.Keys) candidateIds.Add(id);

        if (candidateIds.Count == 0)
            return ([], effectiveMode);

        var chunkById = accessible.ToDictionary(c => c.Id);
        var candidates = new List<RetrievedChunk>();

        foreach (var id in candidateIds)
        {
            if (!chunkById.TryGetValue(id, out var chunk))
                continue;

            sparseRanking.TryGetValue(id, out var sRank);
            denseRanking.TryGetValue(id, out var dRank);
            sparseScores.TryGetValue(id, out var sScore);
            denseScores.TryGetValue(id, out var dScore);

            double rrf = 0;
            if (sRank > 0) rrf += 1.0 / (RrfK + sRank);
            if (dRank > 0) rrf += 1.0 / (RrfK + dRank);

            // 4. Lightweight Reranking (pair-level query-chunk interaction + branch specificity boost)
            double rerankBoost = ComputeRerankBoost(normalizedQuery, queryTerms, chunk, branchId);
            double finalScore = mode switch
            {
                RetrievalMode.DenseVector when usedDense => dScore + rerankBoost * 0.05,
                RetrievalMode.SparseBm25 => sScore + rerankBoost,
                _ => (usedDense ? rrf * 60.0 + dScore * 0.45 : sScore * 0.15) + rerankBoost * 0.25
            };

            candidates.Add(new RetrievedChunk(
                Chunk: chunk,
                FinalScore: Math.Round(finalScore, 4),
                SparseScore: Math.Round(sScore, 4),
                DenseScore: Math.Round(dScore, 4),
                RrfScore: Math.Round(rrf, 5),
                SparseRank: sRank > 0 ? sRank : null,
                DenseRank: dRank > 0 ? dRank : null));
        }

        var ranked = candidates
            .OrderByDescending(c => c.FinalScore)
            .Take(candidatePool)
            .ToList();

        // 5. Similarity / Confidence Threshold Gate (Chặn câu hỏi không có bằng chứng trong tài liệu)
        if (ranked.Count == 0)
            return ([], effectiveMode);

        var top = ranked[0];
        var termOverlapRatio = ComputeTermOverlapRatio(queryTerms, top.Chunk);
        bool passesThreshold = mode switch
        {
            RetrievalMode.DenseVector when usedDense =>
                top.DenseScore >= MinDenseThreshold || (top.DenseScore >= 0.30 && termOverlapRatio >= MinSparseOverlap),
            RetrievalMode.SparseBm25 =>
                top.SparseScore >= 2.5 && termOverlapRatio >= 0.25,
            _ when usedDense =>
                top.DenseScore >= MinDenseThreshold
                || (top.DenseScore >= 0.25 && termOverlapRatio >= MinSparseOverlap)
                || (top.SparseScore >= 3.5 && termOverlapRatio >= 0.35),
            _ =>
                top.SparseScore >= 2.5 && termOverlapRatio >= 0.25
        };

        if (!passesThreshold)
            return ([], effectiveMode);

        var selected = diversifyByDocument
            ? DiversifyByDocument(ranked, topK)
            : ranked.Take(topK).ToList();
        return (selected, effectiveMode);
    }

    // Chọn tối đa 2 chunk mỗi tài liệu trước để Guest nhận được thông tin đa dạng từ nhiều khu trọ
    private static List<RetrievedChunk> DiversifyByDocument(List<RetrievedChunk> ranked, int topK)
    {
        var result = new List<RetrievedChunk>(topK);
        var perDoc = new Dictionary<long, int>();
        foreach (var item in ranked)
        {
            if (result.Count >= topK) break;
            var count = perDoc.GetValueOrDefault(item.Chunk.DocumentId);
            if (count < 2)
            {
                result.Add(item);
                perDoc[item.Chunk.DocumentId] = count + 1;
            }
        }
        foreach (var item in ranked)
        {
            if (result.Count >= topK) break;
            if (!result.Contains(item)) result.Add(item);
        }
        return result;
    }

    private static string ExpandDomainSynonyms(string normalized)
    {
        var extra = new List<string>();
        foreach (var (colloquial, canonical) in DomainSynonyms)
        {
            if ($" {normalized} ".Contains($" {colloquial} ", StringComparison.Ordinal))
                extra.Add(canonical);
        }
        return extra.Count > 0 ? $"{normalized} {string.Join(' ', extra)}" : normalized;
    }

    private static HashSet<string> ExtractTerms(string normalized) =>
        normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 2 && !StopWords.Contains(w))
            .ToHashSet();

    private static double ComputeTermOverlapRatio(HashSet<string> queryTerms, KnowledgeChunk chunk)
    {
        if (queryTerms.Count == 0)
            return 0;

        var chunkTerms = chunk.NormalizedContent.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        int matched = queryTerms.Count(t => chunkTerms.Contains(t));
        return (double)matched / queryTerms.Count;
    }

    private static double ComputeLexicalScore(string normalizedQuery, HashSet<string> queryTerms, KnowledgeChunk chunk)
    {
        if (queryTerms.Count == 0)
            return 0;

        var normHeading = TextChunker.NormalizeVietnamese(chunk.HeadingPath);
        var chunkTerms = chunk.NormalizedContent.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var headingTerms = normHeading.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();

        double score = 0;
        int matchedCount = 0;
        foreach (var term in queryTerms)
        {
            if (headingTerms.Contains(term))
            {
                score += 2.2;
                matchedCount++;
            }
            else if (chunkTerms.Contains(term))
            {
                score += 1.0;
                matchedCount++;
            }
        }

        // Exact code/number boost (e.g., "FAQ-01", "23h30", "3.500", "P.101", "170")
        foreach (Match m in Regex.Matches(normalizedQuery, @"\b(?:faq\s*\d+|dieu\s*\d+|\d{2,})\b"))
        {
            if (chunk.NormalizedContent.Contains(m.Value, StringComparison.Ordinal))
                score += 3.0;
        }

        if (matchedCount == 0)
            return 0;

        return score * (0.5 + 0.5 * matchedCount / queryTerms.Count);
    }

    private static double ComputeRerankBoost(string normalizedQuery, HashSet<string> queryTerms, KnowledgeChunk chunk, long? tenantBranchId)
    {
        double boost = 0;
        var normHeading = TextChunker.NormalizeVietnamese(chunk.HeadingPath);

        // Bigram phrase match boost in heading or content
        var words = normalizedQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length - 1; i++)
        {
            var bigram = $"{words[i]} {words[i + 1]}";
            if (normHeading.Contains(bigram, StringComparison.Ordinal))
                boost += 0.35;
            else if (chunk.NormalizedContent.Contains(bigram, StringComparison.Ordinal))
                boost += 0.15;
        }

        // Branch-specific document takes strong priority over chain-wide document
        if (tenantBranchId.HasValue && chunk.BranchId == tenantBranchId.Value)
            boost += 0.45;

        // Specific landlord document takes priority over generic system guide for policy questions
        if (chunk.LandlordId > 0)
            boost += 0.20;

        return Math.Min(boost, 1.5);
    }
}
