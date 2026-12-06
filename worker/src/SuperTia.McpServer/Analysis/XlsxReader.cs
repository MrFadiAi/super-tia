// New in the C# port (the Python host used openpyxl in read-only/data-only mode). A small
// .xlsx reader on System.IO.Compression + System.Xml.Linq: shared strings, inline strings and
// numbers read as text, every sheet of the workbook in workbook order, the first row of a
// sheet being its header row — the behaviour extract_hmi_screens relied on for HMITags.xlsx.
// No NuGet package is needed for this.

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace SuperTia.McpServer.Analysis;

/// <summary>One sheet of a workbook: its name and its rows (cells as openpyxl's values_only would
/// return them after str(): numbers as Python prints them, None as null).</summary>
public sealed class XlsxSheet
{
    public XlsxSheet(string name, List<List<string?>> rows)
    {
        Name = name;
        Rows = rows;
    }

    public string Name { get; }

    public List<List<string?>> Rows { get; }
}

public static class XlsxReader
{
    private const string NsMain = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string NsRelDoc = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>Read every sheet of an .xlsx file in workbook order. Throws InvalidDataException
    /// when the file is not a usable workbook (the callers treat that as "no tags").</summary>
    public static List<XlsxSheet> ReadAll(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var sharedStrings = ReadSharedStrings(zip);
        var sheetTargets = ReadSheetTargets(zip);

        var sheets = new List<XlsxSheet>();
        foreach (var (name, target) in sheetTargets)
        {
            var entry = zip.GetEntry(target);
            if (entry is null)
            {
                // Some writers use an absolute part name ("/xl/worksheets/sheet1.xml")
                entry = zip.GetEntry(target.TrimStart('/'));
            }

            if (entry is null)
            {
                sheets.Add(new XlsxSheet(name, new List<List<string?>>()));
                continue;
            }

            sheets.Add(new XlsxSheet(name, ReadSheet(entry, sharedStrings)));
        }

        return sheets;
    }

    private static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var strings = new List<string>();
        var entry = zip.GetEntry("xl/sharedStrings.xml");
        if (entry is null)
        {
            return strings;
        }

        using var stream = entry.Open();
        var root = XDocument.Load(stream).Root;
        if (root is null)
        {
            return strings;
        }

        foreach (var si in root.Elements())
        {
            if (si.Name != XName.Get("si", NsMain))
            {
                continue;
            }

            // Plain <t>, rich-text runs <r><t>, but not phonetic runs <rPh><t>
            var sb = new StringBuilder();
            foreach (var t in si.Descendants())
            {
                if (t.Name != XName.Get("t", NsMain))
                {
                    continue;
                }

                if (t.Parent?.Name == XName.Get("rPh", NsMain))
                {
                    continue;
                }

                sb.Append(t.Value);
            }

            strings.Add(sb.ToString());
        }

        return strings;
    }

    private static List<(string Name, string Target)> ReadSheetTargets(ZipArchive zip)
    {
        var targets = new List<(string, string)>();
        var workbookEntry = zip.GetEntry("xl/workbook.xml");
        if (workbookEntry is null)
        {
            return targets;
        }

        var rels = new Dictionary<string, string>(StringComparer.Ordinal);
        var relsEntry = zip.GetEntry("xl/_rels/workbook.xml.rels");
        if (relsEntry is not null)
        {
            using var relsStream = relsEntry.Open();
            foreach (var rel in XDocument.Load(relsStream).Root?.Elements() ?? Enumerable.Empty<XElement>())
            {
                var id = (string?)rel.Attribute("Id");
                var target = (string?)rel.Attribute("Target");
                if (id is null || target is null)
                {
                    continue;
                }

                // Relative targets are relative to xl/; absolute ones start with "/"
                rels[id] = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target.TrimStart('/');
            }
        }

        using var stream = workbookEntry.Open();
        var root = XDocument.Load(stream).Root;
        if (root is null)
        {
            return targets;
        }

        var sheetsElement = root.Element(XName.Get("sheets", NsMain));
        if (sheetsElement is null)
        {
            return targets;
        }

        var index = 0;
        foreach (var sheet in sheetsElement.Elements(XName.Get("sheet", NsMain)))
        {
            index++;
            var name = (string?)sheet.Attribute("name") ?? "Sheet" + index;
            var relId = (string?)sheet.Attribute(XName.Get("id", NsRelDoc));
            var target = relId is not null && rels.TryGetValue(relId, out var t)
                ? t
                : "xl/worksheets/sheet" + index + ".xml";
            targets.Add((name, target));
        }

        return targets;
    }

    private static List<List<string?>> ReadSheet(ZipArchiveEntry entry, List<string> sharedStrings)
    {
        using var stream = entry.Open();
        var root = XDocument.Load(stream).Root;
        var rows = new List<List<(int Col, string? Value)>>();
        var maxCol = 0;
        if (root is not null)
        {
            var sheetData = root.Element(XName.Get("sheetData", NsMain));
            foreach (var row in sheetData?.Elements(XName.Get("row", NsMain)) ?? Enumerable.Empty<XElement>())
            {
                var cells = new List<(int Col, string? Value)>();
                var nextCol = 1;
                foreach (var cell in row.Elements(XName.Get("c", NsMain)))
                {
                    var col = ColumnIndex((string?)cell.Attribute("r")) ?? nextCol;
                    nextCol = col + 1;
                    var value = ReadCell(cell, sharedStrings);
                    cells.Add((col, value));
                    if (col > maxCol)
                    {
                        maxCol = col;
                    }
                }

                if (cells.Count > 0)
                {
                    rows.Add(cells);
                }
            }

            // The dimension can announce a wider sheet than the cells we saw
            var dimension = (string?)root.Element(XName.Get("dimension", NsMain))?.Attribute("ref");
            if (dimension is not null)
            {
                var end = dimension.Split(':').Last();
                var endCol = ColumnIndex(end);
                if (endCol.HasValue && endCol.Value > maxCol)
                {
                    maxCol = endCol.Value;
                }
            }
        }

        // Materialise as full-width rows (openpyxl pads to the sheet width with None)
        var result = new List<List<string?>>();
        foreach (var cells in rows)
        {
            var line = new string?[Math.Max(maxCol, cells.Max(c => c.Col))];
            foreach (var (col, value) in cells)
            {
                if (col - 1 < line.Length)
                {
                    line[col - 1] = value;
                }
            }

            result.Add(line.ToList());
        }

        return result;
    }

    private static string? ReadCell(XElement cell, List<string> sharedStrings)
    {
        var type = (string?)cell.Attribute("t");
        var v = cell.Element(XName.Get("v", NsMain));
        var raw = v is null ? null : v.Value;

        switch (type)
        {
            case "s":
            {
                if (raw is not null && int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index)
                    && index >= 0 && index < sharedStrings.Count)
                {
                    return sharedStrings[index];
                }

                return null;
            }

            case "inlineStr":
            {
                var isElement = cell.Element(XName.Get("is", NsMain));
                if (isElement is null)
                {
                    return null;
                }

                var sb = new StringBuilder();
                foreach (var t in isElement.Descendants(XName.Get("t", NsMain)))
                {
                    if (t.Parent?.Name != XName.Get("rPh", NsMain))
                    {
                        sb.Append(t.Value);
                    }
                }

                return sb.ToString();
            }

            case "b":
                return raw is null ? null : (raw == "1" ? "True" : "False");

            case "str":
            case "e":
                return raw;
        }

        if (raw is null)
        {
            return null;
        }

        // Numbers: openpyxl yields int for "5" and float for "5.0" / "1E3"; str() prints them as Python does
        return PythonNumberText(raw);
    }

    /// <summary>str(int("5")) = "5"; str(float("5.0")) = "5.0"; str(1e16) = "1e+16"; str(1e-05) = "1e-05";
    /// str(1e15) = "1000000000000000.0". Python switches to exponent notation when the exponent of the
    /// first digit is &lt; -4 or &gt;= 16; .NET's shortest round-trip does so at other thresholds.</summary>
    internal static string PythonNumberText(string raw)
    {
        var text = raw.Trim();
        if (text.Length == 0)
        {
            return text;
        }

        var isFloat = text.IndexOf('.') >= 0 || text.IndexOf('e') >= 0 || text.IndexOf('E') >= 0;
        if (!isFloat)
        {
            return long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer)
                ? integer.ToString(CultureInfo.InvariantCulture)
                : text;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return text;
        }

        if (double.IsNaN(number) || double.IsInfinity(number))
        {
            return number.ToString(CultureInfo.InvariantCulture);
        }

        // Shortest round-trip digits (d.ddd × 10^exp)
        var roundTrip = Math.Abs(number).ToString("R", CultureInfo.InvariantCulture);
        string digits;
        int exponent;
        var e = roundTrip.IndexOf('E');
        if (e >= 0)
        {
            digits = roundTrip.Substring(0, e).Replace(".", string.Empty);
            exponent = int.Parse(roundTrip.Substring(e + 1), CultureInfo.InvariantCulture);
        }
        else
        {
            var dot = roundTrip.IndexOf('.');
            var integerPart = dot >= 0 ? roundTrip.Substring(0, dot) : roundTrip;
            var fraction = dot >= 0 ? roundTrip.Substring(dot + 1) : string.Empty;
            var significantInteger = integerPart.TrimStart('0');
            digits = (integerPart + fraction).TrimStart('0').TrimEnd('0');
            if (significantInteger.Length > 0)
            {
                exponent = significantInteger.Length - 1;
            }
            else
            {
                var firstFractionDigit = fraction.TrimStart('0').Length;
                exponent = firstFractionDigit == 0 ? 0 : -(fraction.Length - firstFractionDigit + 1);
            }
        }

        var sign = double.IsNegative(number) ? "-" : string.Empty;
        if (digits.Length == 0)
        {
            return sign + "0.0";
        }

        if (exponent < -4 || exponent >= 16)
        {
            var mantissa = digits.Length > 1 ? digits[0] + "." + digits.Substring(1) : digits;
            return sign + mantissa + "e" + (exponent < 0 ? "-" : "+") + Math.Abs(exponent).ToString(CultureInfo.InvariantCulture).PadLeft(2, '0');
        }

        if (exponent >= digits.Length - 1)
        {
            return sign + digits + new string('0', exponent - (digits.Length - 1)) + ".0";
        }

        if (exponent >= 0)
        {
            return sign + digits.Substring(0, exponent + 1) + "." + digits.Substring(exponent + 1);
        }

        return sign + "0." + new string('0', -exponent - 1) + digits;
    }

    private static int? ColumnIndex(string? cellReference)
    {
        if (string.IsNullOrEmpty(cellReference))
        {
            return null;
        }

        var col = 0;
        foreach (var c in cellReference)
        {
            if (c is >= 'A' and <= 'Z')
            {
                col = col * 26 + (c - 'A' + 1);
            }
            else if (c is >= 'a' and <= 'z')
            {
                col = col * 26 + (c - 'a' + 1);
            }
            else
            {
                break;
            }
        }

        return col > 0 ? col : null;
    }
}
