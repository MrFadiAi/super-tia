#if !LEGACY_TIA_V16
// TIA Portal V16 has no WinCC Unified: this file is only compiled for V18 and V21 (see TiaHmiEngine.V16.cs).
using Siemens.Engineering;
using Siemens.Engineering.HmiUnified;
using Siemens.Engineering.HmiUnified.HmiTags;
using SuperTia.Merge.Hmi;

namespace SuperTia.Openness.Merge;

/// <summary>
/// One Unified panel as <see cref="HmiPanelCopy"/> sees it. Every failure of TIA Portal becomes an
/// <see cref="HmiPanelException"/>: a refusal of this tag or this panel, or (PortalGone) a TIA Portal that
/// stopped answering. Of a tag never its attribute list and of a connection never its driver properties: each
/// made a headless TIA Portal crash.
/// The panel keeps every TIA Portal object it makes or touches (made tag tables, made or changed tags), so
/// nothing after a make is ever found by name again. On this TIA Portal (measured 2026-12-18, 23 panels) a
/// just-made tag table never becomes findable by name: TagTables.Find(name) returns null for the whole
/// session, and the first by-name use of the table — the two-argument Tags.Create(name, table) — throws
/// "Tag table not found.". Waiting does not help: that copy waited 8 seconds per panel and all 23 failed.
/// Working through the objects instead is what made the same copy succeed (2,666/2,666 operations).
/// </summary>
public sealed class HmiPanel : IHmiPanel
{
    private readonly HmiSoftware _software;
    // The tag tables this panel makes, and every tag it makes or touches, by name. One copy of one panel runs
    // on one HmiPanel instance (HmiWriter.Apply/Undo), so the caches live exactly as long as the copy does.
    private readonly Dictionary<string, HmiTagTable> _madeTables = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HmiTag> _tags = new(StringComparer.OrdinalIgnoreCase);

    public HmiPanel(HmiSoftware software) => _software = software;

    public bool HasTagTable(string name) => Call(() => _madeTables.ContainsKey(name)
        || _software.TagTables.Find(name) != null);

    public bool TagTableIsEmpty(string name) => Call(() =>
        (_madeTables.TryGetValue(name, out var made) ? made : _software.TagTables.Find(name))?.Tags.Count == 0);

    /// <summary>
    /// Makes the tag table and keeps the object TIA Portal hands back. Nothing waits for the table to become
    /// findable by name — on this TIA Portal it never does (see the class doc) — and no tag is ever made
    /// through the two-argument Tags.Create(name, table): that lookup is what threw "Tag table not found."
    /// on fresh tables. The old wait-for-registration approach measured 2026-12-18: 8 seconds per panel,
    /// all 23 panels failed, and the empty tables could not even be removed again by name.
    /// </summary>
    public void CreateTagTable(string name)
    {
        Run(() =>
        {
            var made = _software.TagTables.Create(name);
            _madeTables[name] = made;
        });
    }

    /// <summary>
    /// Makes the tag through the named table's own tag composition — the table object is already in hand
    /// (made in this copy or found once), so TIA Portal never looks the fresh name up again. The tag object is
    /// kept for MakeLike, the put-back and the read-back; nothing polls for it.
    /// </summary>
    public void CreateTag(string name, string table)
    {
        Run(() =>
        {
            var made = TableFor(table).Tags.Create(name);
            _tags[name] = made;
        });
    }

    public void DeleteTagTable(string name) => Run(() =>
    {
        var table = _madeTables.TryGetValue(name, out var made) ? made : Table(name);
        table.Delete();
        _madeTables.Remove(name);
    });

    public bool HasTag(string name) => Call(() => TagOrNull(name) != null);

    public HmiTagInfo? FindTag(string name)
    {
        var tag = Call(() => TagOrNull(name));
        return tag == null ? null : Call(() => HmiReader.ReadTag(tag));
    }

    public void MakeLike(string name, HmiTagInfo wanted) => Run(() => HmiWriter.MakeLike(Tag(name), wanted));

    public void DeleteTag(string name) => Run(() =>
    {
        var tag = Tag(name);
        tag.Delete();
        _tags.Remove(name);
    });

    private HmiTagTable Table(string name) =>
        FindTable(name) ?? throw new HmiPanelException("the tag table " + name + " is not on the panel any more");

    /// <summary>The table for tags to be made in: the one this copy made, or one found once by name.</summary>
    private HmiTagTable TableFor(string name) => _madeTables.TryGetValue(name, out var made) ? made
        : Table(name);

    /// <summary>
    /// The tag table by name. Find first; when TIA Portal does not register the name (measured on fresh tables:
    /// Find stays null for the whole session), the whole composition is walked and every table's name is read —
    /// the walk sees what Find does not. Null when neither finds it.
    /// </summary>
    private HmiTagTable? FindTable(string name)
    {
        try
        {
            var found = _software.TagTables.Find(name);
            if (found != null) return found;
            foreach (var table in _software.TagTables)
                if (string.Equals(table.Name, name, StringComparison.OrdinalIgnoreCase)) return table;
            return null;
        }
        // TIA Portal refusing to look up a table is not "the panel has no such table": only a portal that
        // stopped answering is swallowed here. Every other refusal goes out.
        catch (EngineeringException ex) when (!PortalGone(ex)) { return null; }
    }

    private HmiTag Tag(string name) =>
        TagOrNull(name) ?? throw new HmiPanelException("the tag " + name + " is not on the panel any more");

    /// <summary>The tag by name: a made or touched one from the cache, or one found by name and cached.</summary>
    private HmiTag? TagOrNull(string name) =>
        _tags.TryGetValue(name, out var known) ? known : CacheTag(name);

    /// <summary>Finds the tag by name (one COM call) and caches it when TIA Portal does register it.</summary>
    private HmiTag? CacheTag(string name)
    {
        var tag = HmiReader.FindTag(_software, name);
        if (tag != null) _tags[name] = tag;
        return tag;
    }

    private static T Call<T>(Func<T> work)
    {
        try
        {
            return work();
        }
        catch (Exception ex)
        {
            throw Translate(ex);
        }
    }

    private static void Run(Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            throw Translate(ex);
        }
    }

    /// <summary>
    /// True when TIA Portal stopped answering: its instance is gone. V18 then throws NonRecoverableException,
    /// or EngineeringObjectDisposedException for every call after it (which is an EngineeringException, not an
    /// ObjectDisposedException). The copy stops then: nothing more can be written to any panel.
    /// </summary>
    public static bool PortalGone(Exception ex)
    {
        for (var e = ex; e != null; e = e.InnerException)
        {
            if (e is HmiPanelException panel && panel.PortalGone) return true;
            if (e is NonRecoverableException || e is EngineeringObjectDisposedException || e is ObjectDisposedException) return true;
        }
        return false;
    }

    internal static Exception Translate(Exception ex)
    {
        if (ex is HmiPanelException) return ex;
        var inner = ex;
        while (inner.InnerException != null) inner = inner.InnerException;
        return new HmiPanelException(HmiRefusal.LastLine(inner.Message), PortalGone(ex), ex);
    }
}
#endif
