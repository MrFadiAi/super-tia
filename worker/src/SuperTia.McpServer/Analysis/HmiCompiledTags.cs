// The compiled HMI runtime folder (IM/HMI/I/<n>/Saved/general/) carries the tag NAME catalog in
// dpIdentification.rdf: bare length-prefixed names after 0x70 markers, plus category strings
// (CONN%<connection>, CYCL%<cycle>, ALCL%<alarm class>). The per-tag property join (connection,
// PLC tag, data type) is not in this file — only the names — so the loader resolves presence:
// a tag referenced by a screen whose name appears in the catalog is "present in the compiled
// data" instead of the misleading "(not found in HMITags.xlsx)". HMITags.xlsx keeps precedence
// wherever it exists; this loader is only the offline fallback.

using System.Text.RegularExpressions;

namespace SuperTia.McpServer.Analysis;

public static class HmiCompiledTags
{
    private static readonly Regex CategoryPattern = new(@"^(CONN|CYCL|ALCL)%", RegexOptions.Compiled);

    /// <summary>Names of the category strings (CONN%/CYCL%/ALCL%) in the catalog.</summary>
    public sealed class Catalog
    {
        public HashSet<string> Names { get; } = new(StringComparer.Ordinal);
        public List<string> Connections { get; } = new();
        public List<string> Cycles { get; } = new();
        public List<string> AlarmClasses { get; } = new();
        public string SourcePath { get; set; } = "";
    }

    /// <summary>Probe paths: <c>IM/HMI/I/&lt;n&gt;/Saved/general/dpIdentification.rdf</c> per instance.</summary>
    public static List<string> FindCatalogs(string projectPath)
    {
        var found = new List<string>();
        var baseDir = Path.Combine(projectPath, "IM", "HMI", "I");
        if (!Directory.Exists(baseDir))
        {
            return found;
        }

        try
        {
            foreach (var dir in Directory.EnumerateDirectories(baseDir))
            {
                var candidate = Path.Combine(dir, "Saved", "general", "dpIdentification.rdf");
                if (File.Exists(candidate))
                {
                    found.Add(candidate);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // unreadable tree: no catalogs
        }

        return found;
    }

    /// <summary>Load one dpIdentification.rdf into a catalog (names + category lists).</summary>
    public static Catalog Load(string path)
    {
        var catalog = new Catalog { SourcePath = path };
        try
        {
            var data = File.ReadAllBytes(path);
            foreach (var record in RdfRecords.ReadMarked(data, 0x70))
            {
                var text = record.Text;
                if (CategoryPattern.IsMatch(text))
                {
                    var category = text.Split('%')[1..];
                    var joined = string.Join("%", category);
                    if (text.StartsWith("CONN%", StringComparison.Ordinal))
                    {
                        catalog.Connections.Add(joined);
                    }
                    else if (text.StartsWith("CYCL%", StringComparison.Ordinal))
                    {
                        catalog.Cycles.Add(joined);
                    }
                    else
                    {
                        catalog.AlarmClasses.Add(joined);
                    }

                    continue;
                }

                catalog.Names.Add(text);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // unreadable catalog: empty names
        }

        return catalog;
    }

    /// <summary>Combined name set over every instance's catalog (union; instances share the tag set).</summary>
    public static Catalog LoadAll(string projectPath)
    {
        var combined = new Catalog();
        foreach (var path in FindCatalogs(projectPath))
        {
            var one = Load(path);
            combined.Names.UnionWith(one.Names);
            combined.Connections.AddRange(one.Connections);
            combined.Cycles.AddRange(one.Cycles);
            combined.AlarmClasses.AddRange(one.AlarmClasses);
            combined.SourcePath = combined.SourcePath.Length == 0 ? path : combined.SourcePath + ";" + path;
        }

        return combined;
    }

    /// <summary>Build the offline fallback tag dictionary: every catalog name maps to a row marked
    /// "present in the compiled data" (connection/PLC tag unknown without HMITags.xlsx).</summary>
    public static Dictionary<string, HmiTagRow> BuildFallback(Catalog catalog)
    {
        var tags = new Dictionary<string, HmiTagRow>(StringComparer.Ordinal);
        foreach (var name in catalog.Names)
        {
            tags[name] = new HmiTagRow
            {
                HmiTag = name,
                PlcTag = "(offline: name found in the compiled HMI data; connection and PLC tag need HMITags.xlsx)",
            };
        }

        return tags;
    }
}
