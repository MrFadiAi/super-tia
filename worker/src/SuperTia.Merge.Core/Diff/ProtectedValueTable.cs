using System.Xml;
using SuperTia.Merge.Exports;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Diff;

/// <summary>Start values of one object on several PLCs: one row per PLC, one column per member whose value differs.</summary>
public sealed class ValueTable
{
    public string Title { get; set; } = "";
    public List<string> Plcs { get; } = new();
    public List<string> Columns { get; } = new();

    /// <summary>PLC software name to column name to value.</summary>
    public Dictionary<string, Dictionary<string, string>> Cells { get; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class ProtectedValueTable
{
    public static ValueTable Build(string objectName, Snapshot snapshot, IEnumerable<string> plcs)
    {
        var table = new ValueTable { Title = objectName };
        var values = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var allPaths = new List<string>();
        foreach (var plc in plcs)
        {
            var entry = snapshot.EntriesOf(plc).FirstOrDefault(e =>
                                (e.Kind == ObjectKind.Block || e.Kind == ObjectKind.Type)
                                && string.Equals(e.Name, objectName, StringComparison.OrdinalIgnoreCase));
            if (entry == null || !entry.IsExported) continue;
            DataDefinition definition;
            try { definition = DataDefinitionReader.Read(snapshot.ObjectPath(entry.Hash)); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException || ex is InvalidDataException)
            {
                continue;
            }
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var member in definition.Members.Where(m => m.HasStartValue))
            {
                row[member.Path] = member.StartValue;
                if (!allPaths.Contains(member.Path)) allPaths.Add(member.Path);
            }
            values[plc] = row;
            table.Plcs.Add(plc);
        }

        foreach (var path in allPaths)
            if (values.Values.Select(r => r.ContainsKey(path) ? r[path] : "(not set)").Distinct().Count() > 1)
                table.Columns.Add(path);
        foreach (var plc in table.Plcs)
        {
            var cells = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var column in table.Columns) cells[column] = values[plc].ContainsKey(column) ? values[plc][column] : "(not set)";
            table.Cells[plc] = cells;
        }
        return table;
    }
}
