using System.Globalization;
using System.Text.RegularExpressions;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

/// <summary>Only retrieved, cited content can support an answer. User input is never evidence.</summary>
public static class AnswerVerifier
{
    private static readonly Regex NumberPattern = new(
        @"(?<!\d)(?<value>\d+(?:[.,]\d+)*)(?:\s*(?<scale>nghìn|ngàn|nghin|ngan|triệu|trieu|k)(?!\p{L}))?",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FinancialWords = new(
        @"\b(gia|phi|tien|coc|phat|free|bao nhieu|mien phi|thanh toan|tien dien|tien nuoc|tien coc|tien phong|tien thue|tien rac|tien wifi|tien ve sinh|phu thu|hoan coc|hoan tien|dong tien|dong thue|dong kwh|vnd|vndong)\b",
        RegexOptions.Compiled);
    private static readonly Regex MoneyPattern = new(
        @"\d[\d.,]*\s*(?:đ|dong|đồng|vnd|vnđ|k\b|nghìn|ngàn|triệu|nghin|ngan|trieu)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public record VerificationResult(bool IsValid, bool NumericCheckPassed,
        List<KnowledgeChunk> VerifiedChunks, string? FailureReason);

    public static VerificationResult Verify(string answer, IReadOnlyList<string>? citedChunkKeys,
        IReadOnlyList<RetrievedChunk> retrievedChunks, string? userQuestion = null)
    {
        VerificationResult Fail(string reason, List<KnowledgeChunk>? chunks = null) => new(false, false, chunks ?? [], reason);
        if (string.IsNullOrWhiteSpace(answer) || retrievedChunks.Count == 0)
            return Fail("Câu trả lời rỗng hoặc không có ngữ cảnh.");

        var byKey = retrievedChunks.GroupBy(r => r.Chunk.ChunkKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Chunk, StringComparer.OrdinalIgnoreCase);
        var financial = RequiresFinancialEvidence(userQuestion ?? "", answer);
        var verified = new List<KnowledgeChunk>();
        foreach (var key in citedChunkKeys ?? [])
        {
            if (string.IsNullOrWhiteSpace(key) || !byKey.TryGetValue(key.Trim(), out var chunk))
                return Fail("Nguồn trích dẫn không thuộc tài liệu đã truy xuất.");
            if (!verified.Contains(chunk)) verified.Add(chunk);
        }
        if (financial && verified.Count == 0)
            return Fail("Câu trả lời về giá/phí thiếu nguồn trích dẫn hợp lệ.");
        // Nonfinancial legacy answers can use retrieved evidence, but financial claims never invent citations.
        var sources = verified.Count > 0 ? verified : retrievedChunks.Take(2).Select(r => r.Chunk).ToList();
        // Parent context may contain a different tariff/article; only the actual cited chunk supports claims.
        var sourceNumbers = sources.SelectMany(c => Numbers(c.Content)).ToHashSet(StringComparer.Ordinal);
        if (Numbers(answer).Any(n => !sourceNumbers.Contains(n)))
            return Fail("Số liệu trong câu trả lời không có trong đoạn nguồn được dẫn.", sources);

        var policyPermission = Regex.IsMatch(TextChunker.NormalizeVietnamese(userQuestion ?? ""),
            @"\b(co duoc|cho phep|duoc phep|cam|ngoai le)\b");
        if (financial || policyPermission)
        {
            // An amount existing somewhere in a price table is insufficient: it must describe
            // the same fee and conditions. Accept a complete passage, or the exact sequence
            // of complete cited passages. Never accept a bag of numbers or sentence fragments.
            var claim = CanonicalText(answer);
            var completePassage = sources.Any(c =>
                string.Equals(CanonicalText(c.Content), claim, StringComparison.Ordinal));
            var completeCitedSequence = verified.Count > 1 && string.Equals(
                CanonicalText(string.Join("\n\n", verified.Select(c => c.Content))), claim, StringComparison.Ordinal);
            if (claim.Length == 0 || !(completePassage || completeCitedSequence))
                return Fail("Nội dung chính sách chưa khớp nguyên văn điều kiện trong nguồn.", sources);
        }
        return new(true, true, sources, null);
    }

    public static bool RequiresFinancialEvidence(string question, string answer) => IsFinancial(question) || IsFinancial(answer);

    private static bool IsFinancial(string text) =>
        FinancialWords.IsMatch(TextChunker.NormalizeVietnamese(text)) || MoneyPattern.IsMatch(text);

    private static string CanonicalText(string text) =>
        Regex.Replace(text.Replace("**", "").Replace("`", ""), @"\s+", " ").Trim().ToLowerInvariant();

    private static IEnumerable<string> Numbers(string text)
    {
        foreach (Match match in NumberPattern.Matches(text))
        {
            var value = match.Groups["value"].Value;
            var scale = TextChunker.NormalizeVietnamese(match.Groups["scale"].Value);
            var grouped = Regex.IsMatch(value, @"^\d{1,3}(?:[.,]\d{3})+$");
            var normalized = grouped ? value.Replace(".", "").Replace(",", "") : value.Replace(',', '.');
            if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            {
                yield return "invalid:" + value;
                continue;
            }
            var multiplier = scale switch { "k" or "nghin" or "ngan" => 1000, "trieu" => 1000000, _ => 1 };
            if (number > decimal.MaxValue / multiplier)
            {
                yield return "invalid:" + value;
                continue;
            }
            number *= multiplier;
            yield return number.ToString("G29", CultureInfo.InvariantCulture);
        }
    }
}
