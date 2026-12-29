using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using UglyToad.PdfPig;

namespace RentalManagement.Services.Rag.Services;

public static class DocumentExtractor
{
    private static readonly string[] AllowedExtensions = [".md", ".txt", ".docx", ".pdf"];

    public static bool IsSupportedExtension(string fileName)
    {
        var ext = Path.GetExtension(fileName)?.ToLowerInvariant() ?? "";
        return AllowedExtensions.Contains(ext);
    }

    public static string ExtractText(Stream stream, string fileName)
    {
        var ext = Path.GetExtension(fileName)?.ToLowerInvariant() ?? ".txt";
        var raw = ext switch
        {
            ".md" or ".txt" => ReadPlainText(stream),
            ".docx" => ExtractDocx(stream),
            ".pdf" => ExtractPdf(stream),
            _ => throw new NotSupportedException($"Định dạng tệp '{ext}' chưa được hỗ trợ. Chỉ hỗ trợ: .md, .txt, .docx, .pdf.")
        };

        return CleanText(raw);
    }

    public static string CleanText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return string.Empty;

        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        // Remove invisible control characters except newline and tab
        normalized = Regex.Replace(normalized, @"[\u0000-\u0008\u000B\u000C\u000E-\u001F\u007F]", "");
        // Collapse excessive spaces on a line while preserving markdown table pipes
        var lines = normalized.Split('\n')
            .Select(line => Regex.Replace(line.TrimEnd(), @"[ \t]{2,}", " "));
        normalized = string.Join("\n", lines);
        // Collapse 3+ blank lines to 2
        normalized = Regex.Replace(normalized, @"\n{3,}", "\n\n").Trim();
        return normalized;
    }

    private static string ReadPlainText(Stream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return reader.ReadToEnd();
    }

    private static string ExtractDocx(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        var entry = archive.GetEntry("word/document.xml")
            ?? throw new InvalidDataException("Tệp DOCX không hợp lệ (không tìm thấy word/document.xml).");

        using var entryStream = entry.Open();
        var doc = XDocument.Load(entryStream);
        XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body = doc.Root?.Element(w + "body");
        if (body is null)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var element in body.Elements())
        {
            if (element.Name == w + "p")
            {
                var text = string.Concat(element.Descendants(w + "t").Select(t => t.Value)).Trim();
                if (string.IsNullOrWhiteSpace(text))
                    continue;

                var styleVal = element.Element(w + "pPr")?.Element(w + "pStyle")?.Attribute(w + "val")?.Value ?? "";
                if (styleVal.StartsWith("Heading1", StringComparison.OrdinalIgnoreCase) || styleVal.Equals("Title", StringComparison.OrdinalIgnoreCase))
                    sb.AppendLine($"# {text}");
                else if (styleVal.StartsWith("Heading2", StringComparison.OrdinalIgnoreCase))
                    sb.AppendLine($"## {text}");
                else if (styleVal.StartsWith("Heading3", StringComparison.OrdinalIgnoreCase))
                    sb.AppendLine($"### {text}");
                else
                    sb.AppendLine(text);

                sb.AppendLine();
            }
            else if (element.Name == w + "tbl")
            {
                // Preserve table structure as Markdown table so prices/fees don't lose row-column relationships
                var rows = element.Elements(w + "tr").ToList();
                for (int r = 0; r < rows.Count; r++)
                {
                    var cells = rows[r].Elements(w + "tc")
                        .Select(tc => string.Join(" ", tc.Descendants(w + "t").Select(t => t.Value)).Trim().Replace("|", "/"))
                        .ToList();
                    if (cells.Count == 0 || cells.All(string.IsNullOrWhiteSpace))
                        continue;

                    sb.AppendLine("| " + string.Join(" | ", cells) + " |");
                    if (r == 0)
                        sb.AppendLine("| " + string.Join(" | ", cells.Select(_ => "---")) + " |");
                }
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    private static string ExtractPdf(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        ms.Position = 0;

        using var pdf = PdfDocument.Open(ms);
        var sb = new StringBuilder();
        foreach (var page in pdf.GetPages())
        {
            var pageText = page.Text?.Trim();
            if (string.IsNullOrWhiteSpace(pageText))
                continue;

            sb.AppendLine($"[[PAGE:{page.Number}]]");
            sb.AppendLine(pageText);
            sb.AppendLine();
        }

        return sb.ToString();
    }
}
