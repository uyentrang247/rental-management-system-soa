using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace RentalManagement.Services.Billing.Services;

public record MeterTemplateRow(
    long RoomId,
    string BranchName,
    string RoomCode,
    string TenantName,
    int ElectricityOld,
    int WaterOld,
    string Note);

public class ParsedMeterRow
{
    public int RowNumber { get; set; }
    public long? RoomId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string RoomCode { get; set; } = string.Empty;
    public int? BillingMonth { get; set; }
    public int? BillingYear { get; set; }
    public string? ElectricityOldRaw { get; set; }
    public string? ElectricityNewRaw { get; set; }
    public string? WaterOldRaw { get; set; }
    public string? WaterNewRaw { get; set; }
}

public class MeterSpreadsheetParseResult
{
    public bool Success { get; set; }
    public string? ErrorMessage { get; set; }
    public List<ParsedMeterRow> Rows { get; set; } = new();
}

/// <summary>
/// Tạo file mẫu .xlsx chuẩn OOXML và đọc dữ liệu từ .xlsx / .csv bằng .NET BCL (không cần gói NuGet ngoài).
/// </summary>
public static class MeterExcelHelper
{
    private const long MaxXmlEntryBytes = 20 * 1024 * 1024;
    private const int MaxDataRows = 1000;
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static byte[] BuildTemplateXlsx(int month, int year, IReadOnlyList<MeterTemplateRow> rows)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipEntry(zip, "[Content_Types].xml", BuildContentTypesXml());
            WriteZipEntry(zip, "_rels/.rels", BuildRootRelsXml());
            WriteZipEntry(zip, "xl/workbook.xml", BuildWorkbookXml());
            WriteZipEntry(zip, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml());
            WriteZipEntry(zip, "xl/styles.xml", BuildStylesXml());
            WriteZipEntry(zip, "xl/worksheets/sheet1.xml", BuildDataSheetXml(rows));
            WriteZipEntry(zip, "xl/worksheets/sheet2.xml", BuildGuideSheetXml(month, year));
        }

        return ms.ToArray();
    }

    public static MeterSpreadsheetParseResult ParseFile(Stream stream, string fileName)
    {
        var ext = Path.GetExtension(fileName ?? string.Empty).ToLowerInvariant();
        if (ext == ".csv")
            return ParseCsv(stream);
        if (ext == ".xlsx")
            return ParseXlsx(stream);

        return new MeterSpreadsheetParseResult
        {
            Success = false,
            ErrorMessage = "Chỉ hỗ trợ định dạng tệp Excel (.xlsx) hoặc CSV (.csv)."
        };
    }

    // ==================== 1. XLSX GENERATOR ====================
    private static void WriteZipEntry(ZipArchive zip, string path, string content)
    {
        var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), Utf8NoBom);
        writer.Write(content);
    }

    private static string BuildContentTypesXml() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
          <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
          <Default Extension="xml" ContentType="application/xml"/>
          <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
          <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
          <Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
          <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
        </Types>
        """;

    private static string BuildRootRelsXml() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
        </Relationships>
        """;

    private static string BuildWorkbookXml() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <sheets>
            <sheet name="ChiSoDienNuoc" sheetId="1" r:id="rId1"/>
            <sheet name="HuongDan" sheetId="2" r:id="rId2"/>
          </sheets>
        </workbook>
        """;

    private static string BuildWorkbookRelsXml() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
          <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
        </Relationships>
        """;

    private static string BuildStylesXml() =>
        """
        <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <fonts count="3">
            <font><sz val="11"/><name val="Calibri"/></font>
            <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font>
            <font><b/><sz val="11"/><color rgb="FF18332F"/><name val="Calibri"/></font>
          </fonts>
          <fills count="5">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FF087D68"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFF1F5F9"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFFFFBEB"/><bgColor indexed="64"/></patternFill></fill>
          </fills>
          <borders count="2">
            <border><left/><right/><top/><bottom/><diagonal/></border>
            <border>
              <left style="thin"><color rgb="FFD9E5E0"/></left>
              <right style="thin"><color rgb="FFD9E5E0"/></right>
              <top style="thin"><color rgb="FFD9E5E0"/></top>
              <bottom style="thin"><color rgb="FFD9E5E0"/></bottom>
              <diagonal/>
            </border>
          </borders>
          <cellStyleXfs count="1">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0"/>
          </cellStyleXfs>
          <cellXfs count="5">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="3" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center"/></xf>
            <xf numFmtId="0" fontId="0" fillId="4" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
            <xf numFmtId="0" fontId="2" fillId="3" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center"/></xf>
          </cellXfs>
        </styleSheet>
        """;

    private static string BuildDataSheetXml(IReadOnlyList<MeterTemplateRow> rows)
    {
        var headers = new[]
        {
            "Chi nhánh",
            "Mã phòng",
            "Khách thuê",
            "Điện cũ (kWh)",
            "Điện mới (kWh)",
            "Nước cũ (m³)",
            "Nước mới (m³)",
            "Ghi chú",
            "ID phòng"
        };

        var sheetData = new XElement(MainNs + "sheetData");

        var headerRow = new XElement(MainNs + "row", new XAttribute("r", 1), new XAttribute("ht", 26), new XAttribute("customHeight", 1));
        for (int c = 0; c < headers.Length; c++)
            headerRow.Add(CreateInlineStrCell(ColumnLetter(c) + "1", headers[c], styleIndex: 1));
        sheetData.Add(headerRow);

        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            var rowNum = i + 2;
            var rowEl = new XElement(MainNs + "row", new XAttribute("r", rowNum), new XAttribute("ht", 21), new XAttribute("customHeight", 1));
            rowEl.Add(CreateInlineStrCell($"A{rowNum}", r.BranchName, styleIndex: 2));
            rowEl.Add(CreateInlineStrCell($"B{rowNum}", r.RoomCode, styleIndex: 4));
            rowEl.Add(CreateInlineStrCell($"C{rowNum}", r.TenantName, styleIndex: 2));
            rowEl.Add(CreateNumberCell($"D{rowNum}", r.ElectricityOld, styleIndex: 2));
            rowEl.Add(CreateEmptyCell($"E{rowNum}", styleIndex: 3));
            rowEl.Add(CreateNumberCell($"F{rowNum}", r.WaterOld, styleIndex: 2));
            rowEl.Add(CreateEmptyCell($"G{rowNum}", styleIndex: 3));
            rowEl.Add(CreateInlineStrCell($"H{rowNum}", r.Note, styleIndex: 2));
            rowEl.Add(CreateNumberCell($"I{rowNum}", r.RoomId, styleIndex: 2));
            sheetData.Add(rowEl);
        }

        var worksheet = new XElement(MainNs + "worksheet",
            new XElement(MainNs + "sheetViews",
                new XElement(MainNs + "sheetView",
                    new XAttribute("tabSelected", 1),
                    new XAttribute("workbookViewId", 0),
                    new XElement(MainNs + "pane",
                        new XAttribute("ySplit", 1),
                        new XAttribute("topLeftCell", "A2"),
                        new XAttribute("activePane", "bottomLeft"),
                        new XAttribute("state", "frozen")))),
            new XElement(MainNs + "cols",
                CreateCol(1, 26),
                CreateCol(2, 13),
                CreateCol(3, 22),
                CreateCol(4, 15),
                CreateCol(5, 15),
                CreateCol(6, 15),
                CreateCol(7, 15),
                CreateCol(8, 34),
                CreateCol(9, 11)),
            sheetData);

        return SerializeXml(worksheet);
    }

    private static string BuildGuideSheetXml(int month, int year)
    {
        var lines = new[]
        {
            $"HƯỚNG DẪN IMPORT CHỈ SỐ ĐIỆN NƯỚC - KỲ {month:D2}/{year}",
            "1. Điền chỉ số mới vào 2 cột màu vàng: 'Điện mới (kWh)' và 'Nước mới (m³)' ở sheet ChiSoDienNuoc.",
            "2. Không đổi tên cột tiêu đề ở dòng 1. Các cột 'Điện cũ' và 'Nước cũ' đã được hệ thống điền sẵn từ kỳ trước.",
            "3. Với phòng chưa ghi kỳ nào (kỳ đầu tiên), bạn có thể nhập lại 'Điện cũ' và 'Nước cũ' theo công tơ lúc bàn giao.",
            "4. Các dòng để trống cả 'Điện mới' và 'Nước mới' sẽ được hệ thống tự động bỏ qua (có thể nhập từng đợt).",
            "5. Quy tắc kiểm tra: chỉ số mới >= chỉ số cũ; số đầu kỳ phải khớp số cuối kỳ trước; không ghi đè kỳ đã lập hóa đơn.",
            "6. Sau khi lưu file, quay lại mục 'Import Excel' trên hệ thống để xem trước kết quả kiểm tra rồi xác nhận lưu."
        };

        var sheetData = new XElement(MainNs + "sheetData");
        for (int i = 0; i < lines.Length; i++)
        {
            var rowNum = i + 1;
            var rowEl = new XElement(MainNs + "row", new XAttribute("r", rowNum), new XAttribute("ht", 22), new XAttribute("customHeight", 1));
            rowEl.Add(CreateInlineStrCell($"A{rowNum}", lines[i], styleIndex: i == 0 ? 1 : 0));
            sheetData.Add(rowEl);
        }

        var worksheet = new XElement(MainNs + "worksheet",
            new XElement(MainNs + "cols", CreateCol(1, 105)),
            sheetData);

        return SerializeXml(worksheet);
    }

    private static XElement CreateCol(int index, double width) =>
        new(MainNs + "col",
            new XAttribute("min", index),
            new XAttribute("max", index),
            new XAttribute("width", width.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("customWidth", 1));

    private static XElement CreateInlineStrCell(string cellRef, string value, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("t", "inlineStr"),
            new XAttribute("s", styleIndex),
            new XElement(MainNs + "is",
                new XElement(MainNs + "t",
                    new XAttribute(XNamespace.Xml + "space", "preserve"),
                    value ?? string.Empty)));

    private static XElement CreateNumberCell(string cellRef, long value, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex),
            new XElement(MainNs + "v", value.ToString(CultureInfo.InvariantCulture)));

    private static XElement CreateEmptyCell(string cellRef, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex));

    private static string SerializeXml(XElement root)
    {
        var doc = new XDocument(new XDeclaration("1.0", "UTF-8", "yes"), root);
        using var sw = new Utf8StringWriter();
        doc.Save(sw);
        return sw.ToString();
    }

    private sealed class Utf8StringWriter : StringWriter
    {
        public override Encoding Encoding => Utf8NoBom;
    }

    private static string ColumnLetter(int colIndex)
    {
        var sb = new StringBuilder();
        var n = colIndex + 1;
        while (n > 0)
        {
            n--;
            sb.Insert(0, (char)('A' + (n % 26)));
            n /= 26;
        }
        return sb.ToString();
    }

    // ==================== 2. XLSX / CSV PARSER ====================
    private static MeterSpreadsheetParseResult ParseXlsx(Stream stream)
    {
        try
        {
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
            var sharedStrings = ReadSharedStrings(zip);
            var sheetEntry = FindFirstWorksheetEntry(zip);
            if (sheetEntry == null)
            {
                return new MeterSpreadsheetParseResult
                {
                    Success = false,
                    ErrorMessage = "Không tìm thấy trang tính dữ liệu trong file Excel."
                };
            }

            var doc = LoadXmlSafe(sheetEntry);
            var rawRows = new List<(int RowNum, Dictionary<int, string> Cells)>();
            var rowElements = doc.Descendants(MainNs + "sheetData").Elements(MainNs + "row");

            int fallbackRowNum = 0;
            foreach (var rowEl in rowElements)
            {
                fallbackRowNum++;
                var rowNum = int.TryParse(rowEl.Attribute("r")?.Value, out var rParsed) ? rParsed : fallbackRowNum;
                var cells = new Dictionary<int, string>();
                int seqCol = 0;

                foreach (var cell in rowEl.Elements(MainNs + "c"))
                {
                    var cellRef = cell.Attribute("r")?.Value;
                    var colIdx = TryParseColumnIndex(cellRef, out var parsedCol) ? parsedCol : seqCol;
                    seqCol = colIdx + 1;

                    var val = ReadCellValue(cell, sharedStrings);
                    if (!string.IsNullOrWhiteSpace(val))
                        cells[colIdx] = val.Trim();
                }

                if (cells.Count > 0)
                    rawRows.Add((rowNum, cells));

                if (rawRows.Count > MaxDataRows + 10)
                {
                    return new MeterSpreadsheetParseResult
                    {
                        Success = false,
                        ErrorMessage = $"File vượt quá giới hạn tối đa {MaxDataRows} dòng dữ liệu mỗi lần import."
                    };
                }
            }

            return ExtractMeterRows(rawRows);
        }
        catch (InvalidDataException)
        {
            return new MeterSpreadsheetParseResult
            {
                Success = false,
                ErrorMessage = "Tệp .xlsx không hợp lệ hoặc bị hỏng. Vui lòng lưu lại đúng định dạng Excel Workbook (.xlsx)."
            };
        }
        catch (Exception ex) when (ex is XmlException or InvalidOperationException)
        {
            return new MeterSpreadsheetParseResult
            {
                Success = false,
                ErrorMessage = $"Không đọc được nội dung file Excel: {ex.Message}"
            };
        }
    }

    private static MeterSpreadsheetParseResult ParseCsv(Stream stream)
    {
        try
        {
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
            var lines = new List<string>();
            while (reader.ReadLine() is { } line)
            {
                lines.Add(line);
                if (lines.Count > MaxDataRows + 10)
                {
                    return new MeterSpreadsheetParseResult
                    {
                        Success = false,
                        ErrorMessage = $"File vượt quá giới hạn tối đa {MaxDataRows} dòng dữ liệu mỗi lần import."
                    };
                }
            }

            if (lines.Count == 0)
            {
                return new MeterSpreadsheetParseResult { Success = false, ErrorMessage = "File CSV trống." };
            }

            var firstNonEmpty = lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? string.Empty;
            var delimiter = firstNonEmpty.Count(c => c == ';') > firstNonEmpty.Count(c => c == ',') ? ';' : ',';

            var rawRows = new List<(int RowNum, Dictionary<int, string> Cells)>();
            for (int i = 0; i < lines.Count; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var cols = SplitCsvLine(lines[i], delimiter);
                var dict = new Dictionary<int, string>();
                for (int c = 0; c < cols.Count; c++)
                {
                    var v = cols[c].Trim();
                    if (!string.IsNullOrEmpty(v))
                        dict[c] = v;
                }
                if (dict.Count > 0)
                    rawRows.Add((i + 1, dict));
            }

            return ExtractMeterRows(rawRows);
        }
        catch (Exception ex)
        {
            return new MeterSpreadsheetParseResult
            {
                Success = false,
                ErrorMessage = $"Không đọc được file CSV: {ex.Message}"
            };
        }
    }

    private static MeterSpreadsheetParseResult ExtractMeterRows(List<(int RowNum, Dictionary<int, string> Cells)> rawRows)
    {
        if (rawRows.Count == 0)
            return new MeterSpreadsheetParseResult { Success = false, ErrorMessage = "File không có dữ liệu." };

        var headerIdx = -1;
        ColumnMap? map = null;
        for (int i = 0; i < Math.Min(rawRows.Count, 10); i++)
        {
            var candidate = TryBuildColumnMap(rawRows[i].Cells);
            if (candidate != null)
            {
                headerIdx = i;
                map = candidate;
                break;
            }
        }

        if (map == null || headerIdx < 0)
        {
            return new MeterSpreadsheetParseResult
            {
                Success = false,
                ErrorMessage = "Không nhận diện được cột tiêu đề. File cần có tối thiểu các cột: 'Mã phòng', 'Điện mới', 'Nước mới' (khuyên dùng file mẫu tải từ hệ thống)."
            };
        }

        var result = new List<ParsedMeterRow>();
        for (int i = headerIdx + 1; i < rawRows.Count; i++)
        {
            var (rowNum, cells) = rawRows[i];
            string? Get(int? col) => col.HasValue && cells.TryGetValue(col.Value, out var v) ? v : null;

            var branchName = Get(map.BranchNameCol)?.Trim() ?? string.Empty;
            var roomCode = Get(map.RoomCodeCol)?.Trim() ?? string.Empty;
            var roomIdRaw = Get(map.RoomIdCol);
            var eOldRaw = Get(map.ElecOldCol);
            var eNewRaw = Get(map.ElecNewCol);
            var wOldRaw = Get(map.WaterOldCol);
            var wNewRaw = Get(map.WaterNewCol);

            // Bỏ qua dòng hoàn toàn trống
            if (string.IsNullOrWhiteSpace(roomCode) && string.IsNullOrWhiteSpace(roomIdRaw) &&
                string.IsNullOrWhiteSpace(eNewRaw) && string.IsNullOrWhiteSpace(wNewRaw))
                continue;

            long? roomId = null;
            if (!string.IsNullOrWhiteSpace(roomIdRaw) && TryParseWholeNumber(roomIdRaw, out var parsedId) && parsedId > 0)
                roomId = parsedId;

            int? rowMonth = null;
            if (Get(map.MonthCol) is { } mRaw && TryParseWholeNumber(mRaw, out var pm))
                rowMonth = (int)pm;

            int? rowYear = null;
            if (Get(map.YearCol) is { } yRaw && TryParseWholeNumber(yRaw, out var py))
                rowYear = (int)py;

            result.Add(new ParsedMeterRow
            {
                RowNumber = rowNum,
                RoomId = roomId,
                BranchName = branchName,
                RoomCode = roomCode,
                BillingMonth = rowMonth,
                BillingYear = rowYear,
                ElectricityOldRaw = eOldRaw,
                ElectricityNewRaw = eNewRaw,
                WaterOldRaw = wOldRaw,
                WaterNewRaw = wNewRaw
            });
        }

        if (result.Count == 0)
        {
            return new MeterSpreadsheetParseResult
            {
                Success = false,
                ErrorMessage = "File chưa có dòng dữ liệu phòng nào bên dưới hàng tiêu đề."
            };
        }

        return new MeterSpreadsheetParseResult { Success = true, Rows = result };
    }

    public static bool TryParseWholeNumber(string? raw, out long value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var clean = raw.Trim().Replace(" ", "");
        if (long.TryParse(clean, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;

        // Excel đôi khi lưu số nguyên dưới dạng số thực như "125.0" hoặc "1.25E+3"
        if (double.TryParse(clean, NumberStyles.Float, CultureInfo.InvariantCulture, out var dbl) &&
            !double.IsNaN(dbl) && !double.IsInfinity(dbl) &&
            Math.Abs(dbl - Math.Round(dbl)) < 1e-9 &&
            dbl >= long.MinValue && dbl <= long.MaxValue)
        {
            value = (long)Math.Round(dbl);
            return true;
        }

        return false;
    }

    private sealed class ColumnMap
    {
        public int? RoomIdCol { get; set; }
        public int? BranchNameCol { get; set; }
        public int? RoomCodeCol { get; set; }
        public int? MonthCol { get; set; }
        public int? YearCol { get; set; }
        public int? ElecOldCol { get; set; }
        public int? ElecNewCol { get; set; }
        public int? WaterOldCol { get; set; }
        public int? WaterNewCol { get; set; }
    }

    private static ColumnMap? TryBuildColumnMap(Dictionary<int, string> headerCells)
    {
        var map = new ColumnMap();
        foreach (var (colIdx, rawText) in headerCells)
        {
            var h = NormalizeHeader(rawText);
            if (h is "id phong" or "roomid" or "room id" or "ma id phong")
                map.RoomIdCol ??= colIdx;
            else if (h is "chi nhanh" or "co so" or "day tro" or "nha tro" or "ten chi nhanh" or "branch" or "branchname" or "branch name")
                map.BranchNameCol ??= colIdx;
            else if (h is "ma phong" or "phong" or "so phong" or "roomcode" or "room code" or "room")
                map.RoomCodeCol ??= colIdx;
            else if (h is "thang" or "month" or "billingmonth" or "billing month" or "ky thang")
                map.MonthCol ??= colIdx;
            else if (h is "nam" or "year" or "billingyear" or "billing year")
                map.YearCol ??= colIdx;
            else if (h.Contains("dien cu") || h.Contains("dien dau") || h is "electricityold" or "electricity old" or "elec old")
                map.ElecOldCol ??= colIdx;
            else if (h.Contains("dien moi") || h.Contains("dien cuoi") || h is "electricitynew" or "electricity new" or "elec new")
                map.ElecNewCol ??= colIdx;
            else if (h.Contains("nuoc cu") || h.Contains("nuoc dau") || h is "waterold" or "water old")
                map.WaterOldCol ??= colIdx;
            else if (h.Contains("nuoc moi") || h.Contains("nuoc cuoi") || h is "waternew" or "water new")
                map.WaterNewCol ??= colIdx;
        }

        if ((map.RoomCodeCol.HasValue || map.RoomIdCol.HasValue) &&
            map.ElecNewCol.HasValue && map.WaterNewCol.HasValue)
            return map;

        return null;
    }

    public static string NormalizeTextKey(string? text) => NormalizeHeader(text ?? string.Empty);

    private static string NormalizeHeader(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var formD = text.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }
        var noDiacritics = sb.ToString().Normalize(NormalizationForm.FormC)
            .Replace('đ', 'd').Replace('Đ', 'D')
            .ToLowerInvariant();
        // Bỏ phần đơn vị trong ngoặc như (kwh), (m3)
        noDiacritics = Regex.Replace(noDiacritics, @"\([^)]*\)", " ");
        noDiacritics = Regex.Replace(noDiacritics, @"[^a-z0-9]+", " ").Trim();
        return noDiacritics;
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var list = new List<string>();
        var entry = FindZipEntry(zip, "xl/sharedStrings.xml");
        if (entry == null) return list;

        var doc = LoadXmlSafe(entry);
        foreach (var si in doc.Descendants(MainNs + "si"))
        {
            var text = string.Concat(si.Descendants(MainNs + "t").Select(t => t.Value));
            list.Add(text);
        }
        return list;
    }

    private static ZipArchiveEntry? FindFirstWorksheetEntry(ZipArchive zip)
    {
        var workbookEntry = FindZipEntry(zip, "xl/workbook.xml");
        var relsEntry = FindZipEntry(zip, "xl/_rels/workbook.xml.rels");
        if (workbookEntry != null && relsEntry != null)
        {
            var wbDoc = LoadXmlSafe(workbookEntry);
            var relsDoc = LoadXmlSafe(relsEntry);

            var relMap = relsDoc.Descendants(PkgRelNs + "Relationship")
                .Where(r => r.Attribute("Id") != null && r.Attribute("Target") != null)
                .ToDictionary(r => r.Attribute("Id")!.Value, r => r.Attribute("Target")!.Value);

            var firstSheet = wbDoc.Descendants(MainNs + "sheet").FirstOrDefault();
            var rId = firstSheet?.Attribute(RelNs + "id")?.Value;
            if (!string.IsNullOrEmpty(rId) && relMap.TryGetValue(rId, out var target))
            {
                var normalized = target.TrimStart('/');
                if (!normalized.StartsWith("xl/", StringComparison.OrdinalIgnoreCase))
                    normalized = "xl/" + normalized;
                var entry = FindZipEntry(zip, normalized);
                if (entry != null) return entry;
            }
        }

        return FindZipEntry(zip, "xl/worksheets/sheet1.xml");
    }

    private static ZipArchiveEntry? FindZipEntry(ZipArchive zip, string path) =>
        zip.Entries.FirstOrDefault(e => string.Equals(e.FullName.TrimStart('/'), path, StringComparison.OrdinalIgnoreCase));

    private static XDocument LoadXmlSafe(ZipArchiveEntry entry)
    {
        if (entry.Length > MaxXmlEntryBytes)
            throw new InvalidOperationException("Nội dung file Excel quá lớn.");

        using var entryStream = entry.Open();
        using var reader = XmlReader.Create(entryStream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersFromEntities = 1024
        });
        return XDocument.Load(reader);
    }

    private static string ReadCellValue(XElement cell, List<string> sharedStrings)
    {
        var type = cell.Attribute("t")?.Value;
        if (type == "s")
        {
            var idxStr = cell.Element(MainNs + "v")?.Value;
            if (int.TryParse(idxStr, out var idx) && idx >= 0 && idx < sharedStrings.Count)
                return sharedStrings[idx];
            return string.Empty;
        }
        if (type == "inlineStr")
        {
            var isEl = cell.Element(MainNs + "is");
            return isEl == null ? string.Empty : string.Concat(isEl.Descendants(MainNs + "t").Select(t => t.Value));
        }

        return cell.Element(MainNs + "v")?.Value ?? string.Empty;
    }

    private static bool TryParseColumnIndex(string? cellRef, out int colIndex)
    {
        colIndex = 0;
        if (string.IsNullOrEmpty(cellRef)) return false;
        int i = 0;
        while (i < cellRef.Length && char.IsLetter(cellRef[i]))
        {
            colIndex = colIndex * 26 + (char.ToUpperInvariant(cellRef[i]) - 'A' + 1);
            i++;
        }
        if (i == 0) return false;
        colIndex--;
        return true;
    }

    private static List<string> SplitCsvLine(string line, char delimiter)
    {
        var fields = new List<string>();
        var sb = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        sb.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            else if (ch == '"')
            {
                inQuotes = true;
            }
            else if (ch == delimiter)
            {
                fields.Add(sb.ToString());
                sb.Clear();
            }
            else
            {
                sb.Append(ch);
            }
        }

        fields.Add(sb.ToString());
        return fields;
    }
}
