using SuperTia.Merge.Config;
using SuperTia.Merge.Diff;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Window;

/// <summary>An object that seems to hold each PLC's own values.</summary>
public sealed class OwnValue
{
    public ObjectRef Ref { get; set; } = new(ObjectKind.Block, "", "");
    public string Name => Ref.Name;

    /// <summary>How many versions of the object the PLCs of the group have.</summary>
    public int Versions { get; set; }

    /// <summary>How many PLCs of the group have the object in a readable form.</summary>
    public int WithObject { get; set; }

    /// <summary>How many PLCs the group has.</summary>
    public int Plcs { get; set; }
}

/// <summary>An object of a group as a reading has it, to tick on the settings screen.</summary>
public sealed class GroupObject
{
    public string Name { get; set; } = "";

    /// <summary>What it is: "OB 1", "STL FC 10", "SCL FB 20", "GlobalDB 12", "PLC data type", "Tag table".</summary>
    public string What { get; set; } = "";
}

/// <summary>
/// The objects that seem to hold each PLC's own values (proposed to be never written), and the objects of a group
/// as a reading has them. The window shows both on its settings screen (design of 1 December 2026, rule 3.3).
/// </summary>
public static class OwnValues
{
    /// <summary>
    /// The objects that hold each PLC's own values: three or more versions among the PLCs of the group, and no
    /// version on half of the PLCs that have the object or more. A PLC on which the object could not be read does not
    /// count. Tags and constants (one set for a whole PLC) are not proposed. An object that is protected already is
    /// among them: the screen shows it ticked, so that it can be unticked there.
    /// </summary>
    public static IReadOnlyList<OwnValue> Propose(FamilyConfig family, Snapshot snapshot)
    {
        var matrix = Matrix.Compute(family, snapshot);
        var result = new List<OwnValue>();
        foreach (var o in matrix.Objects)
        {
            if (o.Ref.Equals(TagSummary.Ref) || o.Versions.Count < 3) continue;
            var withObject = o.Versions.Sum(v => v.Plcs.Count);
            if (o.Versions[0].Plcs.Count * 2 < withObject)
                result.Add(new OwnValue { Ref = o.Ref, Versions = o.Versions.Count, WithObject = withObject, Plcs = matrix.Plcs.Count });
        }
        return result.OrderBy(v => v.Ref.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Every object of the group as the reading has it, each once by name: blocks, PLC data types and tag tables.
    /// What is protected stands first.
    /// </summary>
    public static IReadOnlyList<GroupObject> ObjectsOf(FamilyConfig family, Snapshot snapshot, Func<string, bool> isProtected)
    {
        var rows = new List<(GroupObject Object, bool Protected)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = snapshot.Entries.Where(e => string.Equals(e.Family, family.Name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.Kind).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            if (seen.Add(entry.Name)) rows.Add((new GroupObject { Name = entry.Name, What = Describe(entry) }, isProtected(entry.Name)));
        }
        return rows.OrderBy(r => r.Protected ? 0 : 1).ThenBy(r => r.Object.Name, StringComparer.OrdinalIgnoreCase).Select(r => r.Object).ToList();
    }

    /// <summary>What an object is, in a few words: "OB 1", "STL FC 10", "GlobalDB 5", "PLC data type", "Tag table".</summary>
    internal static string Describe(ManifestEntry entry)
    {
        if (entry.Kind == ObjectKind.TagTable) return "Tag table";
        if (entry.Kind == ObjectKind.Type) return "PLC data type";
        var type = entry.BlockType.Length > 0 ? entry.BlockType : "Block";
        var withLanguage = entry.Language.Length > 0 && (type == "OB" || type == "FB" || type == "FC");
        return (withLanguage ? entry.Language.ToUpperInvariant() + " " : "") + type + (entry.Number > 0 ? " " + entry.Number : "");
    }
}
