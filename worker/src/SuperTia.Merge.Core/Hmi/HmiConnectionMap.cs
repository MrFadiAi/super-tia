using System.Text.RegularExpressions;

namespace SuperTia.Merge.Hmi;

/// <summary>
/// Which connection of a target panel is the one of a connection of the source panel. The connections of the
/// source belong to the source: they are matched here and never copied.
/// </summary>
public sealed class HmiConnectionMap
{
    /// <summary>One or two digits followed by one letter, standing apart: the cell code, as 03B in PLF-03B-PLC.</summary>
    public static readonly Regex CellCode = new(@"(?<![A-Za-z0-9])\d{1,2}[A-Za-z](?![A-Za-z0-9])", RegexOptions.Compiled);

    private readonly Dictionary<string, string> _map;

    private HmiConnectionMap(Dictionary<string, string> map, List<string> unmatched)
    {
        _map = map;
        Unmatched = unmatched;
    }

    /// <summary>A name with its cell code taken out: PLF-01A-PLC becomes PLF-#-PLC.</summary>
    public static string WithoutCellCode(string name) => CellCode.Replace(name, "#");

    /// <summary>The connections of the source that have no connection on the target panel.</summary>
    public IReadOnlyList<string> Unmatched { get; }

    /// <summary>
    /// Matches every connection of the source to one of the target: the same name first, else the partner PLC
    /// with the same name apart from the cell code, else the one connection left when both have one left.
    /// A connection of the target is used once.
    /// </summary>
    public static HmiConnectionMap Between(HmiInfo source, HmiInfo target)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        List<HmiConnectionInfo> Take(List<HmiConnectionInfo> connections, Func<HmiConnectionInfo, HmiConnectionInfo?> find)
        {
            var rest = new List<HmiConnectionInfo>();
            foreach (var connection in connections)
            {
                var found = find(connection);
                if (found == null)
                {
                    rest.Add(connection);
                    continue;
                }
                map[connection.Name] = found.Name;
                used.Add(found.Name);
            }
            return rest;
        }

        var left = source.Connections.ToList();
        left = Take(left, c => target.Connections.FirstOrDefault(t => !used.Contains(t.Name) && Same(t.Name, c.Name)));
        left = Take(left, c => c.Partner.Length == 0 ? null : target.Connections.FirstOrDefault(t =>
            !used.Contains(t.Name) && t.Partner.Length > 0
            && string.Equals(WithoutCellCode(t.Partner), WithoutCellCode(c.Partner), StringComparison.OrdinalIgnoreCase)));
        if (left.Count == 1)
        {
            var free = target.Connections.Where(t => !used.Contains(t.Name)).ToList();
            if (free.Count == 1)
            {
                map[left[0].Name] = free[0].Name;
                left.Clear();
            }
        }
        return new HmiConnectionMap(map, left.Select(c => c.Name).ToList());
    }

    /// <summary>The connection of the target for a connection of the source; null when there is none. An internal tag needs none.</summary>
    public string? For(string sourceConnection) =>
        string.Equals(sourceConnection, HmiTagInfo.Internal, StringComparison.OrdinalIgnoreCase) ? HmiTagInfo.Internal
        : _map.TryGetValue(sourceConnection, out var target) ? target
        : null;

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
