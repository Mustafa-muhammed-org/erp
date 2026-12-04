using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace ERP.Warehouse.Api.Services;

/// <summary>
/// Shared zero-dependency OpenXML (.xlsx) and UTF-8 BOM (.csv) spreadsheet reader/writer
/// used across catalog import and opening balance workflows.
/// </summary>
public static class SpreadsheetXmlHelper
{
    public static byte[] GenerateCsvTemplate(string[] headers)
    {
        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers));
        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    public static byte[] GenerateXlsxTemplate(
        string sheetName,
        string[] headers,
        int[]? columnWidths = null)
    {
        var safeSheetName = SecurityElement.Escape(sheetName) ?? "Sheet1";

        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteZipEntry(archive, "[Content_Types].xml",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-officedocument.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                  <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                </Types>
                """);

            WriteZipEntry(archive, "_rels/.rels",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);

            WriteZipEntry(archive, "xl/workbook.xml",
                $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                          xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                  <sheets>
                    <sheet name="{safeSheetName}" sheetId="1" r:id="rId1"/>
                  </sheets>
                </workbook>
                """);

            WriteZipEntry(archive, "xl/_rels/workbook.xml.rels",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                  <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                </Relationships>
                """);

            WriteZipEntry(archive, "xl/styles.xml",
                """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <fonts count="2">
                    <font><sz val="11"/><name val="Calibri"/></font>
                    <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font>
                  </fonts>
                  <fills count="3">
                    <fill><patternFill patternType="none"/></fill>
                    <fill><patternFill patternType="gray125"/></fill>
                    <fill><patternFill patternType="solid"><fgColor rgb="FF0F172A"/></patternFill></fill>
                  </fills>
                  <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
                  <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                  <cellXfs count="2">
                    <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                    <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
                  </cellXfs>
                </styleSheet>
                """);

            var colsXml = new StringBuilder();
            for (int i = 0; i < headers.Length; i++)
            {
                var width = columnWidths != null && i < columnWidths.Length ? columnWidths[i] : 18;
                var idx1 = i + 1;
                colsXml.Append($"<col min=\"{idx1}\" max=\"{idx1}\" width=\"{width}\" customWidth=\"1\"/>");
            }

            var cellsXml = new StringBuilder();
            for (int i = 0; i < headers.Length; i++)
            {
                var colRef = ColumnIndexToLetter(i) + "1";
                var escaped = SecurityElement.Escape(headers[i]);
                cellsXml.Append($"<c r=\"{colRef}\" t=\"inlineStr\" s=\"1\"><is><t>{escaped}</t></is></c>");
            }

            WriteZipEntry(archive, "xl/worksheets/sheet1.xml",
                $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                  <cols>
                    {colsXml}
                  </cols>
                  <sheetData>
                    <row r="1">{cellsXml}</row>
                  </sheetData>
                </worksheet>
                """);
        }

        return ms.ToArray();
    }

    public static async Task<List<string[]>> ParseCsvRowsAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        var content = await reader.ReadToEndAsync(ct);
        var rows = new List<string[]>();
        var currentRow = new List<string>();
        var currentField = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < content.Length; i++)
        {
            char c = content[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < content.Length && content[i + 1] == '"')
                    {
                        currentField.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    currentField.Append(c);
                }
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == ',')
                {
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                }
                else if (c == '\r')
                {
                    if (i + 1 < content.Length && content[i + 1] == '\n') i++;
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                    rows.Add(currentRow.ToArray());
                    currentRow.Clear();
                }
                else if (c == '\n')
                {
                    currentRow.Add(currentField.ToString());
                    currentField.Clear();
                    rows.Add(currentRow.ToArray());
                    currentRow.Clear();
                }
                else
                {
                    currentField.Append(c);
                }
            }
        }

        if (currentField.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(currentField.ToString());
            rows.Add(currentRow.ToArray());
        }

        return rows;
    }

    public static List<string[]> ParseXlsxRows(Stream stream)
    {
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);

        var sharedStrings = new List<string>();
        var sstEntry = archive.GetEntry("xl/sharedStrings.xml");
        if (sstEntry != null)
        {
            using var sstStream = sstEntry.Open();
            var sstDoc = XDocument.Load(sstStream);
            XNamespace ns = sstDoc.Root?.GetDefaultNamespace() ?? XNamespace.None;
            foreach (var si in sstDoc.Descendants(ns + "si"))
            {
                var text = string.Concat(si.Descendants(ns + "t").Select(t => t.Value));
                sharedStrings.Add(text);
            }
        }

        var sheetEntry = archive.GetEntry("xl/worksheets/sheet1.xml")
            ?? archive.Entries.FirstOrDefault(e =>
                e.FullName.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase) &&
                e.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase));

        if (sheetEntry == null)
        {
            throw new InvalidDataException("Worksheet not found in XLSX archive.");
        }

        using var sheetStream = sheetEntry.Open();
        var sheetDoc = XDocument.Load(sheetStream);
        XNamespace sNs = sheetDoc.Root?.GetDefaultNamespace() ?? XNamespace.None;

        var rows = new List<string[]>();
        foreach (var rowEl in sheetDoc.Descendants(sNs + "row"))
        {
            var dict = new Dictionary<int, string>();
            int maxCol = -1;
            int fallbackCol = 0;

            foreach (var cellEl in rowEl.Elements(sNs + "c"))
            {
                var cellRef = cellEl.Attribute("r")?.Value;
                int colIdx = !string.IsNullOrWhiteSpace(cellRef) ? ColumnLettersToIndex(cellRef) : fallbackCol;
                fallbackCol = colIdx + 1;
                if (colIdx > maxCol) maxCol = colIdx;

                var typeAttr = cellEl.Attribute("t")?.Value;
                string value = string.Empty;

                if (typeAttr == "s")
                {
                    var vText = cellEl.Element(sNs + "v")?.Value;
                    if (int.TryParse(vText, out int sstIdx) && sstIdx >= 0 && sstIdx < sharedStrings.Count)
                    {
                        value = sharedStrings[sstIdx];
                    }
                }
                else if (typeAttr == "inlineStr")
                {
                    value = string.Concat(cellEl.Descendants(sNs + "t").Select(t => t.Value));
                }
                else
                {
                    value = cellEl.Element(sNs + "v")?.Value ?? string.Empty;
                }

                dict[colIdx] = value;
            }

            if (maxCol >= 0)
            {
                var rowArr = new string[maxCol + 1];
                for (int c = 0; c <= maxCol; c++)
                {
                    rowArr[c] = dict.TryGetValue(c, out var val) ? val : string.Empty;
                }
                rows.Add(rowArr);
            }
        }

        return rows;
    }

    public static string NormalizeHeaderKey(string? raw)
    {
        return (raw ?? string.Empty)
            .Trim()
            .Replace(" ", "")
            .Replace("_", "")
            .Replace("-", "")
            .ToLowerInvariant();
    }

    public static Dictionary<string, int> BuildHeaderIndexMap(
        string[] headerRow,
        IReadOnlyDictionary<string, string>? aliases = null)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < headerRow.Length; i++)
        {
            var clean = NormalizeHeaderKey(headerRow[i]);
            if (string.IsNullOrEmpty(clean)) continue;
            var canonical = aliases != null && aliases.TryGetValue(clean, out var mapped) ? mapped : clean;
            if (!map.ContainsKey(canonical))
            {
                map[canonical] = i;
            }
        }
        return map;
    }

    public static string GetCell(string[] row, Dictionary<string, int> map, string key)
    {
        if (map.TryGetValue(key, out int idx) && idx >= 0 && idx < row.Length)
        {
            return row[idx] ?? string.Empty;
        }
        return string.Empty;
    }

    public static string NormalizeWesternDigits(string? input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            sb.Append(ch switch
            {
                >= '٠' and <= '٩' => (char)('0' + (ch - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (ch - '۰')),
                '٬' => ',',
                '٫' => '.',
                _ => ch
            });
        }
        return sb.ToString();
    }

    public static bool TryParseDecimal(string raw, decimal defaultIfEmpty, out decimal value)
    {
        var normalized = NormalizeWesternDigits(raw).Trim();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            value = defaultIfEmpty;
            return defaultIfEmpty >= 0m;
        }

        return decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out value)
            || decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.CurrentCulture, out value);
    }

    public static bool TryParsePositiveInt(string raw, out int value)
    {
        var normalized = NormalizeWesternDigits(raw).Trim();
        if (int.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value > 0)
        {
            return true;
        }
        value = 0;
        return false;
    }

    private static void WriteZipEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(content.TrimStart());
    }

    private static string ColumnIndexToLetter(int index)
    {
        var sb = new StringBuilder();
        var n = index;
        while (n >= 0)
        {
            sb.Insert(0, (char)('A' + (n % 26)));
            n = (n / 26) - 1;
        }
        return sb.ToString();
    }

    private static int ColumnLettersToIndex(string cellRef)
    {
        int col = 0;
        foreach (char ch in cellRef)
        {
            if (char.IsLetter(ch))
            {
                col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
            }
            else
            {
                break;
            }
        }
        return Math.Max(0, col - 1);
    }
}
