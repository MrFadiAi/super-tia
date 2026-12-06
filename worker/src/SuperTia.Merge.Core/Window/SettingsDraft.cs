using SuperTia.Merge.Config;

namespace SuperTia.Merge.Window;

/// <summary>
/// A group on the settings screen: its name, its PLCs, the objects that are never written in it, and the family of
/// the settings file it comes from.
/// </summary>
public sealed class SettingsGroup
{
    public SettingsGroup(string name, IEnumerable<string> plcs, string originalName, IEnumerable<string>? protectedObjects = null)
    {
        Name = name;
        Plcs = plcs.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        OriginalName = originalName;
        Protected = protectedObjects?.ToList() ?? new List<string>();
    }

    public string Name { get; }
    public IReadOnlyList<string> Plcs { get; }

    /// <summary>The objects that are never written in this group, as the file has them: names, or patterns (globs) written by hand.</summary>
    public IReadOnlyList<string> Protected { get; }

    /// <summary>The family of the settings file this group comes from; empty when the file has no group like it yet.</summary>
    public string OriginalName { get; }
}

/// <summary>
/// What is on the settings screen before it is saved: the groups with their PLCs and their protected objects.
/// Every change gives a new draft and nothing is changed in place, so the window thread can read a draft while
/// another is made. It says why it cannot be saved, and it makes the settings of the file.
///
/// A group is known by its place on the screen (its number in <see cref="Groups"/>), never by its name: two groups
/// can have the same name while he types one, and each must keep its own protected objects.
/// </summary>
public sealed class SettingsDraft
{
    /// <summary>The families of the settings file as they were, by name: what a group keeps besides its PLCs (exclude).</summary>
    private readonly Dictionary<string, FamilyConfig> _original;

    private SettingsDraft(List<SettingsGroup> groups, List<string> plcs, Dictionary<string, FamilyConfig> original)
    {
        Groups = groups;
        Plcs = plcs;
        _original = original;
    }

    public IReadOnlyList<SettingsGroup> Groups { get; }

    /// <summary>Every PLC of the project, in name order.</summary>
    public IReadOnlyList<string> Plcs { get; }

    /// <summary>The PLCs that are in no group: TiaMerge leaves them alone.</summary>
    public IReadOnlyList<string> Ungrouped =>
        Plcs.Where(plc => !Groups.Any(g => g.Plcs.Contains(plc, StringComparer.OrdinalIgnoreCase))).ToList();

    /// <summary>A draft with what the names of the PLCs propose: for a project without settings.</summary>
    public static SettingsDraft Proposed(IReadOnlyList<string> plcs) =>
        new(PlcGroups.Propose(plcs).Groups.Select(g => new SettingsGroup(g.Name, g.Plcs, "")).ToList(), Sorted(plcs), Originals(new TiaMergeConfig()));

    /// <summary>A draft with the settings of the file: the PLCs that each pattern matches are the members of its group.</summary>
    public static SettingsDraft From(TiaMergeConfig config, IReadOnlyList<string> plcs) =>
        new(config.Families.Select(f => new SettingsGroup(f.Name, plcs.Where(f.MatchesPlc), f.Name, f.Protected)).ToList(), Sorted(plcs), Originals(config));

    private static Dictionary<string, FamilyConfig> Originals(TiaMergeConfig config)
    {
        var original = new Dictionary<string, FamilyConfig>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in config.Families) original[family.Name] = family;
        return original;
    }

    private static List<string> Sorted(IReadOnlyList<string> plcs) =>
        plcs.Where(p => (p ?? "").Trim().Length > 0).Select(p => p!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The group with that number on the screen; null when there is none.</summary>
    private SettingsGroup? At(int group) => group >= 0 && group < Groups.Count ? Groups[group] : null;

    private SettingsDraft With(List<SettingsGroup> groups) => new(groups, Plcs.ToList(), _original);

    private List<SettingsGroup> Replaced(int group, SettingsGroup with) =>
        Groups.Select((g, place) => place == group ? with : g).ToList();

    // ---- the groups --------------------------------------------------------------------------------------------------

    /// <summary>Puts a PLC in the group with that number, or in no group when it is null. It leaves every other group.</summary>
    public SettingsDraft MovePlc(string plc, int? group)
    {
        if (group != null && At(group.Value) == null) return this;
        // Out of every group first, also out of the group it goes into: else it stands there twice.
        var groups = Groups.Select((g, place) => place == group
                ? new SettingsGroup(g.Name, g.Plcs.Where(p => !string.Equals(p, plc, StringComparison.OrdinalIgnoreCase)).Append(plc), g.OriginalName, g.Protected)
                : new SettingsGroup(g.Name, g.Plcs.Where(p => !string.Equals(p, plc, StringComparison.OrdinalIgnoreCase)), g.OriginalName, g.Protected))
            .ToList();
        return With(groups);
    }

    /// <summary>Gives a group another name.</summary>
    public SettingsDraft RenameGroup(int group, string newName)
    {
        var current = At(group);
        var wanted = newName.Trim();
        if (current == null || string.Equals(current.Name, wanted, StringComparison.OrdinalIgnoreCase)) return this;
        return With(Replaced(group, new SettingsGroup(wanted, current.Plcs, current.OriginalName, current.Protected)));
    }

    /// <summary>Makes an empty group named "group 1", "group 2", and so on, at the end.</summary>
    public SettingsDraft AddGroup()
    {
        var number = 1;
        while (Groups.Any(g => string.Equals(g.Name, "group " + number, StringComparison.OrdinalIgnoreCase))) number++;
        return With(Groups.Append(new SettingsGroup("group " + number, Array.Empty<string>(), "")).ToList());
    }

    /// <summary>Takes a group away: its PLCs belong to no group then, and what was protected in it is forgotten.</summary>
    public SettingsDraft RemoveGroup(int group) => At(group) == null ? this : With(Groups.Where((g, place) => place != group).ToList());

    // ---- the objects that are never written -------------------------------------------------------------------------

    /// <summary>The patterns of the objects that are never written in a group, as the file has them.</summary>
    public IReadOnlyList<string> ProtectedOf(int group) => At(group)?.Protected.ToList() ?? new List<string>();

    public bool IsProtected(int group, string objectName) =>
        At(group)?.Protected.Any(p => Glob.Matches(p, objectName)) == true;

    /// <summary>
    /// Ticks or unticks an object of a group. objectsOfGroup are the objects of the group as a reading has them:
    /// unticking one object of a pattern written by hand keeps every other object that the pattern matched.
    /// </summary>
    public SettingsDraft Protect(int group, string objectName, bool on, IReadOnlyList<string> objectsOfGroup)
    {
        var current = At(group);
        if (current == null) return this;
        var patterns = current.Protected;
        var kept = patterns.Where(p => !Glob.Matches(p, objectName)).ToList();
        if (on)
        {
            // What a pattern covers already is protected: ticking it changes nothing then (the pattern stays).
            if (kept.Count == patterns.Count) kept.Add(objectName);
            else kept = patterns.ToList();
        }
        else
        {
            foreach (var pattern in patterns.Where(p => Glob.Matches(p, objectName)))
                foreach (var other in objectsOfGroup.Where(o => !string.Equals(o, objectName, StringComparison.OrdinalIgnoreCase) && Glob.Matches(pattern, o)))
                    if (!kept.Any(k => Glob.Matches(k, other))) kept.Add(other);
        }
        return With(Replaced(group, new SettingsGroup(current.Name, current.Plcs, current.OriginalName, kept)));
    }

    /// <summary>Why the draft cannot be saved; empty when it can.</summary>
    public string Problem
    {
        get
        {
            if (Groups.Count == 0) return "Put at least one PLC in a group.";
            foreach (var group in Groups)
            {
                if (group.Name.Trim().Length == 0) return "A group has no name. Click in the name field and type one.";
                if (group.Plcs.Count == 0)
                    return "Group " + group.Name + " has no PLC. Click a PLC to put it in this group, or remove the group.";
                if (Groups.Any(other => other != group && string.Equals(other.Name, group.Name, StringComparison.OrdinalIgnoreCase)))
                    return "The name " + group.Name + " is used twice. Give one of the groups another name.";
            }
            foreach (var plc in Plcs)
            {
                var inGroups = Groups.Where(g => g.Plcs.Contains(plc, StringComparer.OrdinalIgnoreCase)).ToList();
                if (inGroups.Count > 1)
                    return plc + " is in two groups: " + string.Join(" and ", inGroups.Select(g => g.Name)) + ". Click the PLC and choose where it belongs.";
            }
            return "";
        }
    }

    // ---- the settings of the file ------------------------------------------------------------------------------------

    /// <summary>
    /// The settings of the file. A group whose PLCs are the ones its family had keeps the pattern of the file, so
    /// that a pattern written by hand is not replaced; every other group gets a pattern that matches exactly its
    /// PLCs. projectPath is the project that was open; the rest keeps what the basis had.
    /// </summary>
    public TiaMergeConfig ToConfig(TiaMergeConfig basis, string projectPath)
    {
        var config = new TiaMergeConfig { ProjectPath = projectPath, TiaVersion = basis.TiaVersion, StateDir = basis.StateDir, Sync = basis.Sync };
        foreach (var group in Groups)
        {
            var family = new FamilyConfig { Name = group.Name, PlcNamePattern = PatternOf(group), Protected = group.Protected.ToList() };
            if (group.OriginalName.Length > 0 && _original.TryGetValue(group.OriginalName, out var was)) family.Exclude = was.Exclude.ToList();
            config.Families.Add(family);
        }
        config.Validate();
        return config;
    }

    private string PatternOf(SettingsGroup group)
    {
        if (group.OriginalName.Length > 0 && _original.TryGetValue(group.OriginalName, out var was))
        {
            var had = Plcs.Where(was.MatchesPlc);
            var other = Groups.Where(g => g != group).SelectMany(g => g.Plcs);
            if (had.OrderBy(p => p, StringComparer.OrdinalIgnoreCase).SequenceEqual(group.Plcs) && !other.Any(was.MatchesPlc)) return was.PlcNamePattern;
        }
        return PlcGroups.Pattern(group.Plcs, Plcs);
    }
}
