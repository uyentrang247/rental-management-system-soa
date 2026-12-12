using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

/// <summary>
/// Cài đặt 3 chiến lược Chunking chuẩn theo bài giảng RAG:
/// 1. FixedSize (Baseline 1): chia theo số ký tự/token cố định.
/// 2. Recursive (Baseline 2): chia đệ quy theo thứ tự ưu tiên đoạn -> câu -> từ, có overlap.
/// 3. StructureAware (Proposed): chia theo cấu trúc tiêu đề/điều/khoản/bảng + giới hạn token + overlap + Parent-Child.
/// </summary>
public static class TextChunker
{
    private static readonly Regex PageMarkerRegex = new(@"^\[\[PAGE:(\d+)\]\]$", RegexOptions.Compiled);
    private static readonly Regex MarkdownHeadingRegex = new(@"^(#{1,4})\s+(.+)$", RegexOptions.Compiled);
    private static readonly Regex LegalArticleRegex = new(
        @"^(Điều\s+\d+[\.\:]?|CHƯƠNG\s+[IVX\d]+[\.\:]?|Mục\s+\d+[\.\:]?|FAQ-\d+)\s*(.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex SubClauseRegex = new(
        @"^(\d+\.\d+[\.\)]?)\s+(.+)$",
        RegexOptions.Compiled);

    /// <summary>
    /// Ước lượng số token cho văn bản tiếng Việt (~1.35 token / từ hoặc ~3.8 ký tự / token).
    /// </summary>
    public static int EstimateTokens(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;

        var wordCount = Regex.Matches(text, @"\S+").Count;
        var charBased = (int)Math.Ceiling(text.Length / 3.8);
        var wordBased = (int)Math.Ceiling(wordCount * 1.35);
        return Math.Max(1, (charBased + wordBased) / 2);
    }

    public static string NormalizeVietnamese(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var text = value.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }

        return string.Join(" ", Regex.Matches(sb.ToString(), "[a-z0-9]+").Select(m => m.Value));
    }

    public static List<ChunkDraft> Chunk(
        string content,
        string documentTitle,
        ChunkingStrategy strategy = ChunkingStrategy.StructureAware,
        int maxTokens = 320,
        double overlapRatio = 0.15)
    {
        var cleaned = DocumentExtractor.CleanText(content);
        if (string.IsNullOrWhiteSpace(cleaned))
            return [];

        maxTokens = Math.Clamp(maxTokens, 60, 1200);
        overlapRatio = Math.Clamp(overlapRatio, 0.0, 0.4);

        return strategy switch
        {
            ChunkingStrategy.FixedSize => ChunkFixedSize(cleaned, documentTitle, maxTokens, overlapRatio),
            ChunkingStrategy.Recursive => ChunkRecursive(cleaned, documentTitle, maxTokens, overlapRatio),
            _ => ChunkStructureAware(cleaned, documentTitle, maxTokens, overlapRatio)
        };
    }

    private static List<ChunkDraft> ChunkFixedSize(string text, string documentTitle, int maxTokens, double overlapRatio)
    {
        var plain = Regex.Replace(text, @"\[\[PAGE:\d+\]\]\n?", "");
        int maxChars = Math.Max(200, (int)(maxTokens * 3.8));
        int overlapChars = (int)(maxChars * overlapRatio);
        int step = Math.Max(80, maxChars - overlapChars);

        var drafts = new List<ChunkDraft>();
        int idx = 0;
        for (int pos = 0; pos < plain.Length; pos += step)
        {
            int len = Math.Min(maxChars, plain.Length - pos);
            var slice = plain.Substring(pos, len).Trim();
            if (string.IsNullOrWhiteSpace(slice))
                continue;

            drafts.Add(new ChunkDraft(
                HeadingPath: documentTitle,
                ArticleNumber: null,
                PageNumber: null,
                ChunkIndex: idx++,
                Content: slice,
                ParentContent: slice,
                TokenCount: EstimateTokens(slice)));

            if (pos + len >= plain.Length)
                break;
        }

        return drafts;
    }

    private static List<ChunkDraft> ChunkRecursive(string text, string documentTitle, int maxTokens, double overlapRatio)
    {
        var plain = Regex.Replace(text, @"\[\[PAGE:\d+\]\]\n?", "");
        var paragraphs = plain.Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();

        var chunks = PackBlocksWithOverlap(paragraphs, maxTokens, overlapRatio);
        return chunks.Select((c, i) => new ChunkDraft(
            HeadingPath: documentTitle,
            ArticleNumber: null,
            PageNumber: null,
            ChunkIndex: i,
            Content: c,
            ParentContent: c,
            TokenCount: EstimateTokens(c))).ToList();
    }

    private static List<ChunkDraft> ChunkStructureAware(string text, string documentTitle, int maxTokens, double overlapRatio)
    {
        var sections = ParseSections(text, documentTitle);
        var drafts = new List<ChunkDraft>();
        int chunkIndex = 0;

        foreach (var sec in sections)
        {
            if (string.IsNullOrWhiteSpace(sec.Body))
                continue;

            var fullSectionText = string.IsNullOrWhiteSpace(sec.HeadingPath)
                ? sec.Body
                : $"{sec.HeadingPath}\n{sec.Body}";

            // Parent content capped reasonably (~700 tokens) so LLM gets full clause context without overflow
            var parentContent = EstimateTokens(fullSectionText) <= 700
                ? fullSectionText
                : fullSectionText[..Math.Min(fullSectionText.Length, 2600)];

            if (EstimateTokens(fullSectionText) <= maxTokens)
            {
                drafts.Add(new ChunkDraft(
                    HeadingPath: sec.HeadingPath,
                    ArticleNumber: sec.ArticleNumber,
                    PageNumber: sec.PageNumber,
                    ChunkIndex: chunkIndex++,
                    Content: fullSectionText,
                    ParentContent: parentContent,
                    TokenCount: EstimateTokens(fullSectionText)));
                continue;
            }

            // Section exceeds maxTokens: split by logical blocks (keeping tables intact!) with overlap
            var blocks = SplitIntoBlocksPreservingTables(sec.Body);
            var packed = PackBlocksWithOverlap(blocks, Math.Max(80, maxTokens - EstimateTokens(sec.HeadingPath) - 8), overlapRatio);
            foreach (var part in packed)
            {
                var contentWithHeading = string.IsNullOrWhiteSpace(sec.HeadingPath)
                    ? part
                    : $"{sec.HeadingPath}\n{part}";

                drafts.Add(new ChunkDraft(
                    HeadingPath: sec.HeadingPath,
                    ArticleNumber: sec.ArticleNumber,
                    PageNumber: sec.PageNumber,
                    ChunkIndex: chunkIndex++,
                    Content: contentWithHeading,
                    ParentContent: parentContent,
                    TokenCount: EstimateTokens(contentWithHeading)));
            }
        }

        // Fallback if document had no recognized headings at all
        if (drafts.Count == 0)
            return ChunkRecursive(text, documentTitle, maxTokens, overlapRatio);

        return drafts;
    }

    private sealed record ParsedSection(string HeadingPath, string? ArticleNumber, int? PageNumber, string Body);

    private static List<ParsedSection> ParseSections(string text, string documentTitle)
    {
        var lines = text.Split('\n');
        var sections = new List<ParsedSection>();

        string h1 = documentTitle;
        string? h2 = null;
        string? h3 = null;
        string? currentArticle = null;
        int? currentPage = null;
        var currentBody = new List<string>();

        void Flush()
        {
            var body = string.Join("\n", currentBody).Trim();
            currentBody.Clear();
            if (string.IsNullOrWhiteSpace(body))
                return;

            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(h1)) parts.Add(h1);
            if (!string.IsNullOrWhiteSpace(h2)) parts.Add(h2);
            if (!string.IsNullOrWhiteSpace(h3)) parts.Add(h3);
            var path = string.Join(" > ", parts.Distinct(StringComparer.OrdinalIgnoreCase));
            sections.Add(new ParsedSection(path, currentArticle, currentPage, body));
        }

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();
            var pageMatch = PageMarkerRegex.Match(line);
            if (pageMatch.Success)
            {
                currentPage = int.Parse(pageMatch.Groups[1].Value);
                continue;
            }

            var mdMatch = MarkdownHeadingRegex.Match(line);
            if (mdMatch.Success)
            {
                Flush();
                var level = mdMatch.Groups[1].Value.Length;
                var title = mdMatch.Groups[2].Value.Trim();
                if (level == 1)
                {
                    h1 = title;
                    h2 = null;
                    h3 = null;
                    currentArticle = ExtractArticleCode(title);
                }
                else if (level == 2)
                {
                    h2 = title;
                    h3 = null;
                    currentArticle = ExtractArticleCode(title) ?? title;
                }
                else
                {
                    h3 = title;
                    currentArticle = ExtractArticleCode(title) ?? currentArticle;
                }
                continue;
            }

            var legalMatch = LegalArticleRegex.Match(line);
            if (legalMatch.Success && !line.StartsWith("|") && line.Length <= 140)
            {
                Flush();
                h2 = line;
                h3 = null;
                currentArticle = legalMatch.Groups[1].Value.TrimEnd('.', ':');
                continue;
            }

            var subMatch = SubClauseRegex.Match(line);
            if (subMatch.Success && !line.StartsWith("|") && line.Length <= 120 && !line.EndsWith('.'))
            {
                Flush();
                h3 = line;
                continue;
            }

            currentBody.Add(rawLine);
        }

        Flush();
        return sections;
    }

    private static string? ExtractArticleCode(string heading)
    {
        var m = LegalArticleRegex.Match(heading);
        return m.Success ? m.Groups[1].Value.TrimEnd('.', ':') : null;
    }

    private static List<string> SplitIntoBlocksPreservingTables(string body)
    {
        var lines = body.Split('\n');
        var blocks = new List<string>();
        var buffer = new List<string>();
        bool inTable = false;

        void Flush()
        {
            if (buffer.Count == 0) return;
            var text = string.Join("\n", buffer).Trim();
            buffer.Clear();
            if (!string.IsNullOrWhiteSpace(text))
                blocks.Add(text);
        }

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            bool isTableLine = trimmed.StartsWith('|') && trimmed.EndsWith('|');

            if (isTableLine)
            {
                if (!inTable) Flush();
                inTable = true;
                buffer.Add(trimmed);
            }
            else if (string.IsNullOrWhiteSpace(trimmed))
            {
                inTable = false;
                Flush();
            }
            else
            {
                if (inTable) Flush();
                inTable = false;
                buffer.Add(line);
            }
        }

        Flush();
        return blocks;
    }

    private static List<string> PackBlocksWithOverlap(List<string> blocks, int maxTokens, double overlapRatio)
    {
        // Expand oversized non-table blocks into sentences
        var units = new List<string>();
        foreach (var block in blocks)
        {
            if (EstimateTokens(block) <= maxTokens || block.TrimStart().StartsWith('|'))
            {
                units.Add(block);
            }
            else
            {
                var sentences = Regex.Split(block, @"(?<=[\.\!\?\n])\s+")
                    .Select(s => s.Trim())
                    .Where(s => !string.IsNullOrWhiteSpace(s));
                units.AddRange(sentences);
            }
        }

        int overlapTokenBudget = (int)(maxTokens * overlapRatio);
        var result = new List<string>();
        var current = new List<string>();
        int currentTokens = 0;

        foreach (var unit in units)
        {
            int unitTokens = EstimateTokens(unit);
            if (current.Count > 0 && currentTokens + unitTokens > maxTokens)
            {
                result.Add(string.Join("\n", current).Trim());

                // Build overlap tail from the end of current chunk
                var overlap = new List<string>();
                int ovTokens = 0;
                for (int i = current.Count - 1; i >= 0 && ovTokens < overlapTokenBudget; i--)
                {
                    var candidate = current[i];
                    var t = EstimateTokens(candidate);
                    if (ovTokens + t > overlapTokenBudget && overlap.Count > 0)
                        break;
                    overlap.Insert(0, candidate);
                    ovTokens += t;
                }

                current = overlap;
                currentTokens = ovTokens;
            }

            current.Add(unit);
            currentTokens += unitTokens;
        }

        if (current.Count > 0)
            result.Add(string.Join("\n", current).Trim());

        return result;
    }
}
