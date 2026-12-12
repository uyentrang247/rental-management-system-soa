using System.Text.RegularExpressions;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

/// <summary>
/// Hậu kiểm tự động sau khi LLM sinh câu trả lời (Post-Generation Faithfulness Guard):
/// 1. Kiểm tra cited_chunk_ids có thuộc tập Top-K đã truy xuất không.
/// 2. Kiểm tra số liệu quan trọng (giá tiền, giờ giấc, số ngày, SĐT) trong câu trả lời phải tồn tại trong ngữ cảnh nguồn.
/// Ngăn chặn LLM tự bịa giá điện/nước hoặc lấy kiến thức bên ngoài mạng!
/// </summary>
public static class AnswerVerifier
{
    // Match money amounts (3.500, 50.000, 2.500.000), hours (23h30, 05:00), durations (30 ngày, 24 giờ), phone numbers (0905...)
    private static readonly Regex SignificantNumberRegex = new(
        @"(?<!\d)(?:\d{1,3}(?:[.,]\d{3})+|\d{1,2}[h:]\d{2}|0\d{8,9}|\d+\s*(?:ngày|ngay|giờ|gio|tháng|thang|đêm|dem|kwh|m3|người|nguoi|xe|phút|phut|%))(?![\d])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public record VerificationResult(
        bool IsValid,
        bool NumericCheckPassed,
        List<KnowledgeChunk> VerifiedChunks,
        string? FailureReason);

    public static VerificationResult Verify(
        string answer,
        IReadOnlyList<string>? citedChunkKeys,
        IReadOnlyList<RetrievedChunk> retrievedChunks,
        string? userQuestion = null)
    {
        if (string.IsNullOrWhiteSpace(answer) || retrievedChunks.Count == 0)
            return new VerificationResult(false, false, [], "Câu trả lời rỗng hoặc không có ngữ cảnh.");

        var byKey = retrievedChunks.ToDictionary(r => r.Chunk.ChunkKey, r => r.Chunk, StringComparer.OrdinalIgnoreCase);
        var verifiedChunks = new List<KnowledgeChunk>();

        if (citedChunkKeys is { Count: > 0 })
        {
            foreach (var key in citedChunkKeys.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (byKey.TryGetValue(key.Trim(), out var c))
                    verifiedChunks.Add(c);
            }
        }

        // If LLM forgot to fill citedChunkKeys cleanly, bind to top retrieved chunks for verification
        var chunksToCheck = verifiedChunks.Count > 0
            ? verifiedChunks
            : retrievedChunks.Take(2).Select(r => r.Chunk).ToList();

        var sourceBlob = string.Join("\n", chunksToCheck.Select(c => $"{c.ParentContent}\n{c.Content}"));
        if (!string.IsNullOrWhiteSpace(userQuestion))
            sourceBlob += "\n" + userQuestion;
        var combinedSourceNormalized = NormalizeNumbers(sourceBlob);

        var answerNumbers = SignificantNumberRegex.Matches(answer)
            .Select(m => NormalizeToken(m.Value))
            .Distinct()
            .ToList();

        foreach (var num in answerNumbers)
        {
            // Normalize leading zeros (e.g., "02 dem" == "2 dem", "03 ngay" == "3 ngay")
            var strippedZero = Regex.Replace(num, @"\b0+(\d)", "$1");
            var coreDigits = Regex.Replace(strippedZero, @"[^\d]", "");
            bool found = combinedSourceNormalized.Contains(num, StringComparison.OrdinalIgnoreCase)
                || combinedSourceNormalized.Contains(strippedZero, StringComparison.OrdinalIgnoreCase)
                || (coreDigits.Length >= 2 && combinedSourceNormalized.Contains(coreDigits, StringComparison.OrdinalIgnoreCase));

            if (!found)
            {
                return new VerificationResult(
                    IsValid: false,
                    NumericCheckPassed: false,
                    VerifiedChunks: chunksToCheck,
                    FailureReason: $"Phát hiện số liệu '{num}' trong câu trả lời không có trong tài liệu nguồn.");
            }
        }

        return new VerificationResult(
            IsValid: true,
            NumericCheckPassed: true,
            VerifiedChunks: chunksToCheck,
            FailureReason: null);
    }

    private static string NormalizeNumbers(string text)
    {
        var unaccented = TextChunker.NormalizeVietnamese(text);
        var noLeadingZero = Regex.Replace(unaccented, @"\b0+(\d)", "$1");
        // Keep original punctuation-stripped digits too
        var compact = Regex.Replace(text.ToLowerInvariant().Replace(".", "").Replace(",", ""), @"\s+", " ");
        var compactNoZero = Regex.Replace(compact, @"\b0+(\d)", "$1");
        return $"{unaccented} {noLeadingZero} {compact} {compactNoZero}";
    }

    private static string NormalizeToken(string value)
    {
        var s = value.ToLowerInvariant().Trim();
        // Expand Vietnamese currency shorthands: "50k" -> "50000", "3.5k" -> "3500"
        s = Regex.Replace(s, @"(\d+)[.,](\d)k\b", "$1${2}00");
        s = Regex.Replace(s, @"(\d+)k\b", "${1}000");
        return Regex.Replace(s.Replace(".", "").Replace(",", ""), @"\s+", " ");
    }
}
