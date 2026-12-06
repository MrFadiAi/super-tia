using System.Text;

namespace SuperTia.Merge;

/// <summary>Reads and writes single-line CSV fields (RFC 4180 quoting).</summary>
public static class Csv
{
    public static string Escape(string value)
    {
        if (value.IndexOf(',') < 0 && value.IndexOf('"') < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public static string FormatLine(IEnumerable<string> fields) => string.Join(",", fields.Select(Escape));

    public static string[] ParseLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                    else inQuotes = false;
                }
                else current.Append(c);
            }
            else if (c == '"') inQuotes = true;
            else if (c == ',') { fields.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }
        fields.Add(current.ToString());
        return fields.ToArray();
    }
}
