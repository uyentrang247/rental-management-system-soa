using System.Text.RegularExpressions;
using RentalManagement.Services.Rag.Models;

namespace RentalManagement.Services.Rag.Services;

/// <summary>Conservative lexical gate, not a semantic entailment model. Absence is never permission or prohibition.</summary>
public static class EvidenceCoverage
{
    private static readonly HashSet<string> StopWords = new(
        "co duoc khong nha tro phong toi minh ban la thi va hay hoac cho phep hoi the nao bao nhieu tien gia phi mot moi dung roi a nhe vay trong tai cua khi neu voi cac nhung nay do ve can muon phai lam sao xin tren theo se da the that con may voi lai dem ngu muon duoc mien phi".Split(' '));
    private static readonly (string Pattern, string Replacement)[] Aliases =
    [
        (@"\b(wi fi|wifi)\b", "wifi"),
        (@"\b(dong cua)\b", "dong cong"),
        (@"\b(giam gia|giam phi|chiet khau|uu dai)\b", "giamphi"),
        (@"\b(son lai|son tuong|doi mau tuong|son phong)\b", "sontuong"),
        (@"\b(lau nam|lau dai|dai han)\b", "launam")
    ];

    private static string Normalize(string text)
    {
        var normalized = QueryRouter.NormalizeColloquial(TextChunker.NormalizeVietnamese(text));
        foreach (var (pattern, replacement) in Aliases)
            normalized = Regex.Replace(normalized, pattern, replacement);
        return normalized;
    }

    public static bool Covers(string question, IReadOnlyList<RetrievedChunk> chunks)
    {
        var terms = Regex.Matches(Normalize(question), @"[a-z]+")
            .Select(m => m.Value).Where(t => t.Length > 1 && !StopWords.Contains(t)).Distinct().ToArray();
        if (terms.Length == 0) return false;
        var evidence = " " + Regex.Replace(Normalize(string.Join(" ", chunks.Select(c => c.Chunk.Content))), @"[^a-z0-9]+", " ") + " ";
        // Specific modifications and requested benefits must actually be documented.
        if (terms.Any(t => (t is "giamphi" or "sontuong" or "launam") &&
            !evidence.Contains(" " + t + " ", StringComparison.Ordinal))) return false;
        // Concrete entities must not be inferred from rules about a different entity.
        string[] entities = ["tho", "hamster", "chim", "ran", "son", "tuong", "khoan", "dieuhoa", "maylanh"];
        if (terms.Any(t => entities.Contains(t) && !evidence.Contains(" " + t + " ", StringComparison.Ordinal))) return false;
        // Lexical coverage tolerates conversational phrasing; this is a safety heuristic, not entailment.
        return terms.Count(t => evidence.Contains(" " + t + " ", StringComparison.Ordinal)) >= Math.Ceiling(terms.Length * .65);
    }
}
