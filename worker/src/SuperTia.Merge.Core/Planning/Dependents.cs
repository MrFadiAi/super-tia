using SuperTia.Merge.Model;

namespace SuperTia.Merge.Planning;

/// <summary>
/// The objects that change although the plan does not name them: a DB whose data changes because a PLC data
/// type or an FB it uses changes. The sync backs them up with the objects of the plan, so that a rollback
/// brings back their start values too.
/// </summary>
public static class Dependents
{
    /// <summary>
    /// The global and instance DBs of the PLC whose interface uses the PLC data type, directly or through
    /// another PLC data type that uses it.
    /// </summary>
    public static List<ManifestEntry> DbsUsingType(ExportIndex index, string plc, string typeName)
    {
        var affected = TypesChangedWith(index, plc, typeName);
        if (affected == null) return new List<ManifestEntry>();
        return index.ExportedOf(plc)
            .Where(e => e.Kind == ObjectKind.Block && (e.BlockType == "GlobalDB" || e.BlockType == "InstanceDB") && index.UsedTypes(e).Overlaps(affected))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The blocks of the PLC, other than instance DBs, whose interface uses the PLC data type (an FB, FC or OB with
    /// a member of the type, or a global DB), and the other PLC data types of the PLC that use it, each directly or
    /// through another PLC data type that uses it. A compile that adapts them to the changed type gives them new
    /// dates, on every PLC at its own time: TIA Portal's compare calls them different after a copy although nothing
    /// in them differs. Copied again the way TIA Portal copies, the compare says identical (measured on the project
    /// copy). Instance DBs need nothing: they get the dates of their FB when that is copied again.
    /// </summary>
    public static (List<ManifestEntry> Blocks, List<ManifestEntry> Types) UsingType(ExportIndex index, string plc, string typeName)
    {
        var affected = TypesChangedWith(index, plc, typeName);
        if (affected == null) return (new List<ManifestEntry>(), new List<ManifestEntry>());
        var entries = index.ExportedOf(plc);
        var blocks = entries.Where(e => e.Kind == ObjectKind.Block && e.BlockType != "InstanceDB" && index.UsedTypes(e).Overlaps(affected))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var types = entries.Where(e => e.Kind == ObjectKind.Type && affected.Contains(e.Name) && !string.Equals(e.Name, typeName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return (blocks, types);
    }

    /// <summary>
    /// The PLC data types of the PLC that change for anything that uses them when the type changes: the type itself
    /// and every type of the PLC that uses it, also through others. Null when the PLC does not have the type (a data
    /// type of the system, or one the PLC does not have, changes nothing there).
    /// </summary>
    private static HashSet<string>? TypesChangedWith(ExportIndex index, string plc, string typeName)
    {
        var entries = index.ExportedOf(plc);
        // Which PLC data types use which, directly.
        var uses = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in entries.Where(e => e.Kind == ObjectKind.Type)) uses[type.Name] = index.UsedTypes(type);
        if (!uses.ContainsKey(typeName)) return null;

        var affected = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { typeName };
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var pair in uses)
            {
                if (affected.Contains(pair.Key) || !pair.Value.Overlaps(affected)) continue;
                affected.Add(pair.Key);
                grew = true;
            }
        }
        return affected;
    }

    /// <summary>The instance DBs of the FB in the PLC.</summary>
    public static List<ManifestEntry> InstanceDbsOf(ExportIndex index, string plc, string fbName) =>
        index.ExportedOf(plc)
            .Where(e => e.BlockType == "InstanceDB" && string.Equals(index.InstanceOf(e), fbName, StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// The blocks and PLC data types of the PLC, other than the object itself, that refer to the name: they call
    /// the block, read the DB or tag, or use the data type. For an FB also its instance DBs count, because
    /// calling the FB goes through them.
    /// </summary>
    public static List<string> UsersOf(ExportIndex index, string plc, string name, bool isFb)
    {
        var users = new List<string>();
        foreach (var entry in index.ExportedOf(plc).Where(e => e.Kind == ObjectKind.Block || e.Kind == ObjectKind.Type))
        {
            if (string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            if (entry.BlockType == "InstanceDB" && isFb && string.Equals(index.InstanceOf(entry), name, StringComparison.OrdinalIgnoreCase))
                users.Add(entry.Name);
            else if (index.References(entry).Contains(name)) users.Add(entry.Name);
        }
        return users;
    }
}
