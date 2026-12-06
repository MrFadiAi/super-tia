using System.IO.Compression;
using System.Text;

namespace SuperTia.Tests.Analysis;

/// <summary>
/// Writes a small .xlsx (Open XML spreadsheet) for the XlsxReader and HMITags tests. Strings go
/// into the shared string table, numbers become numeric cells (so the reader must do the
/// int/float distinction openpyxl does), null is an empty cell.
/// </summary>
public sealed class XlsxBuilder
{
    private readonly List<(string Name, List<string?[]> Rows)> _sheets = new();
    private readonly List<string> _shared = new();
    private readonly HashSet<string> _sharedRich = new(StringComparer.Ordinal);

    public XlsxBuilder Sheet(string name, params string?[][] rows)
    {
        var copy = rows.Select(r => (string?[])r.Clone()).ToList();
        foreach (var row in copy)
        {
            foreach (var cell in row)
            {
                if (cell is null || IsNumber(cell) || IsInline(cell) || cell is "True" or "False")
                {
                    continue;
                }

                var text = IsRich(cell) ? cell.Substring(5) : cell;
                if (IsRich(cell))
                {
                    _sharedRich.Add(text);
                }

                if (!_shared.Contains(text))
                {
                    _shared.Add(text);
                }
            }
        }

        _sheets.Add((name, copy));
        return this;
    }

    /// <summary>A cell written as a numeric cell (no shared string): "5", "5.0", "1E3", "-2".</summary>
    public static bool IsNumber(string text)
        => text.Length > 0 && (char.IsDigit(text[0]) || text[0] == '-' || text[0] == '+')
           && double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);

    /// <summary>A cell written as an inline string: "inline:Text".</summary>
    public static bool IsInline(string text) => text.StartsWith("inline:", StringComparison.Ordinal);

    /// <summary>A shared string written as rich text runs: "rich:Text" (every other character is its own run).</summary>
    public static bool IsRich(string text) => text.StartsWith("rich:", StringComparison.Ordinal);

    public byte[] ToBytes()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var relDoc = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            var relPkg = "http://schemas.openxmlformats.org/package/2006/relationships";

            var contentTypes = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">")
                .Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>")
                .Append("<Default Extension=\"xml\" ContentType=\"application/xml\"/>")
                .Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
            for (var i = 1; i <= _sheets.Count; i++)
            {
                contentTypes.Append($"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            }

            if (_shared.Count > 0)
            {
                contentTypes.Append("<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/>");
            }

            contentTypes.Append("</Types>");
            Write(zip, "[Content_Types].xml", contentTypes.ToString());
            Write(zip, "_rels/.rels",
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n" +
                $"<Relationships xmlns=\"{relPkg}\"><Relationship Id=\"rId1\" Type=\"{relDoc}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");

            var workbook = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n")
                .Append($"<workbook xmlns=\"{main}\" xmlns:r=\"{relDoc}\"><sheets>");
            var rels = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<Relationships xmlns=\"{relPkg}\">");
            for (var i = 0; i < _sheets.Count; i++)
            {
                workbook.Append($"<sheet name=\"{Esc(_sheets[i].Name)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
                rels.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"{relDoc}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
            }

            workbook.Append("</sheets></workbook>");
            rels.Append("</Relationships>");
            Write(zip, "xl/workbook.xml", workbook.ToString());
            Write(zip, "xl/_rels/workbook.xml.rels", rels.ToString());

            if (_shared.Count > 0)
            {
                var sst = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<sst xmlns=\"{main}\" count=\"{_shared.Count}\" uniqueCount=\"{_shared.Count}\">");
                foreach (var s in _shared)
                {
                    if (_sharedRich.Contains(s))
                    {
                        sst.Append("<si>");
                        for (var i = 0; i < s.Length; i += 2)
                        {
                            var run = s.Substring(i, Math.Min(2, s.Length - i));
                            sst.Append("<r><t>").Append(Esc(run)).Append("</t></r>");
                        }

                        sst.Append("</si>");
                    }
                    else
                    {
                        sst.Append("<si><t>").Append(Esc(s)).Append("</t></si>");
                    }
                }

                sst.Append("</sst>");
                Write(zip, "xl/sharedStrings.xml", sst.ToString());
            }

            for (var i = 0; i < _sheets.Count; i++)
            {
                var sheet = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n<worksheet xmlns=\"{main}\"><sheetData>");
                for (var r = 0; r < _sheets[i].Rows.Count; r++)
                {
                    sheet.Append("<row r=\"").Append(r + 1).Append("\">");
                    var col = 0;
                    foreach (var cell in _sheets[i].Rows[r])
                    {
                        var reference = Column(col) + (r + 1);
                        if (cell is null)
                        {
                            col++;
                            continue;
                        }

                        if (IsNumber(cell))
                        {
                            sheet.Append($"<c r=\"{reference}\"><v>{cell}</v></c>");
                        }
                        else if (cell is "True" or "False")
                        {
                            sheet.Append($"<c r=\"{reference}\" t=\"b\"><v>{(cell == "True" ? 1 : 0)}</v></c>");
                        }
                        else if (IsInline(cell))
                        {
                            sheet.Append($"<c r=\"{reference}\" t=\"inlineStr\"><is><t>{Esc(cell.Substring(7))}</t></is></c>");
                        }
                        else
                        {
                            var text = IsRich(cell) ? cell.Substring(5) : cell;
                            sheet.Append($"<c r=\"{reference}\" t=\"s\"><v>{_shared.IndexOf(text)}</v></c>");
                        }

                        col++;
                    }

                    sheet.Append("</row>");
                }

                sheet.Append("</sheetData></worksheet>");
                Write(zip, $"xl/worksheets/sheet{i + 1}.xml", sheet.ToString());
            }
        }

        return stream.ToArray();
    }

    public string WriteTo(string path)
    {
        System.IO.File.WriteAllBytes(path, ToBytes());
        return path;
    }

    private static void Write(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string Column(int index)
    {
        var name = "";
        index++;
        while (index > 0)
        {
            var remainder = (index - 1) % 26;
            name = (char)('A' + remainder) + name;
            index = (index - 1) / 26;
        }

        return name;
    }

    private static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
