using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace RentalManagement.Services.Rag;

public record FaqEntry(string Id, string Title, string Body);

public class FaqRetriever
{
    private static readonly Dictionary<string, string> Aliases = new()
    {
        ["FAQ-01"] = "bao hong | bao su co | ong nuoc xi | vo nuoc | thiet bi hong",
        ["FAQ-02"] = "sua toi dau | da sua chua | theo doi phieu | tinh trang phieu",
        ["FAQ-03"] = "gui nham phieu | huy yeu cau",
        ["FAQ-04"] = "mua nuoc binh | dat nuoc binh | mua tien ich",
        ["FAQ-05"] = "het hang | vuot ton",
        ["FAQ-06"] = "dieu kien dat hang",
        ["FAQ-07"] = "tra cuu hoa don | xem tien phong",
        ["FAQ-08"] = "qr chuyen khoan | ma thanh toan",
        ["FAQ-09"] = "tra hop dong",
        ["FAQ-10"] = "thong tin phong dang thue",
        ["FAQ-11"] = "thong tin tai khoan",
        ["FAQ-12"] = "xem phong con trong"
    };
    private static readonly HashSet<string> StopWords = new(
        "toi ban em minh cho cua thi bi o dau lam sao gi nao muon hay trong la va co lai roi".Split(' '));
    private static readonly string[] OutsideScope =
    [
        "mat khau", "wifi", "wi fi", "con no bao nhieu", "du lieu nguoi thue khac",
        "so tien phai tra cua toi", "so du cua toi"
    ];
    private readonly IndexedFaq[] entries;
    private readonly Dictionary<string, int> frequencies;

    public FaqRetriever(string markdown)
    {
        var sections = Regex.Matches(markdown.Replace("\r\n", "\n"),
            @"^## (FAQ-\d+) ([^\n]+)\n(.*?)(?=^## |\z)", RegexOptions.Multiline | RegexOptions.Singleline);
        entries = sections.Select(section =>
        {
            var faq = new FaqEntry(section.Groups[1].Value, section.Groups[2].Value, section.Groups[3].Value.Trim());
            var aliases = Aliases.GetValueOrDefault(faq.Id, "");
            string[] labels = [Normalize(faq.Title), .. aliases.Split(" | ", StringSplitOptions.RemoveEmptyEntries)];
            return new IndexedFaq(faq, labels, Terms(string.Join(" ", labels)), Terms(faq.Body));
        }).ToArray();
        if (entries.Length == 0 || entries.Select(entry => entry.Faq.Id).Distinct().Count() != entries.Length)
            throw new InvalidDataException("FAQ phải có ít nhất một mục và mã nguồn không được trùng.");

        frequencies = entries.SelectMany(entry => entry.BodyTerms).GroupBy(word => word)
            .ToDictionary(group => group.Key, group => group.Count());
    }

    public FaqEntry? Find(string question)
    {
        var query = Normalize(question);
        if (OutsideScope.Any(phrase => ContainsPhrase(query, phrase)))
            return null;

        var words = Terms(query);
        var ranked = entries.Select(entry => (Entry: entry, Score: Score(entry, query, words)))
            .Where(result => result.Score >= 4).OrderByDescending(result => result.Score).Take(2).ToArray();
        if (ranked.Length == 0 || ranked.Length == 2 && ranked[0].Score - ranked[1].Score < 0.4)
            return null;

        return ranked[0].Entry.Faq;
    }

    private double Score(IndexedFaq entry, string query, HashSet<string> queryTerms)
    {
        var phrase = entry.Labels.Any(label => ContainsPhrase(query, label)) ? 4 : 0;
        var words = queryTerms.Where(word => entry.LabelTerms.Contains(word) || entry.BodyTerms.Contains(word)).ToArray();
        if (words.Length < 2 && phrase == 0)
            return 0;

        return phrase + words.Sum(word => (entry.LabelTerms.Contains(word) ? 1.6 : 1)
            * Math.Log(1 + (double)entries.Length / (frequencies.GetValueOrDefault(word) + 1)));
    }

    private static bool ContainsPhrase(string value, string phrase) =>
        $" {value} ".Contains($" {phrase} ", StringComparison.Ordinal);

    private static HashSet<string> Terms(string value) => Normalize(value).Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(word => !StopWords.Contains(word)).ToHashSet();

    private static string Normalize(string value)
    {
        var text = value.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var unaccented = string.Concat(text.Where(character =>
            CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark));
        return string.Join(" ", Regex.Matches(unaccented, "[a-z0-9]+").Select(match => match.Value));
    }

    private record IndexedFaq(FaqEntry Faq, string[] Labels, HashSet<string> LabelTerms, HashSet<string> BodyTerms);
}