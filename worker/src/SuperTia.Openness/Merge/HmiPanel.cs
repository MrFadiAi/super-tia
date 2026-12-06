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
/// </summary>
public sealed class HmiPanel : IHmiPanel
{
    private readonly HmiSoftware _software;

    public HmiPanel(HmiSoftware software) => _software = software;

    public bool HasTagTable(string name) => Call(() => _software.TagTables.Find(name) != null);

    public bool TagTableIsEmpty(string name) => Call(() => _software.TagTables.Find(name)?.Tags.Count == 0);

    public void CreateTagTable(string name) => Run(() => _software.TagTables.Create(name));

    public void DeleteTagTable(string name) => Run(() => Table(name).Delete());

    public bool HasTag(string name) => Call(() => HmiReader.FindTag(_software, name) != null);

    public HmiTagInfo? FindTag(string name)
    {
        var tag = Call(() => HmiReader.FindTag(_software, name));
        return tag == null ? null : Call(() => HmiReader.ReadTag(tag));
    }

    public void CreateTag(string name, string table) => Run(() => _software.Tags.Create(name, table));

    public void MakeLike(string name, HmiTagInfo wanted) => Run(() => HmiWriter.MakeLike(Tag(name), wanted));

    public void DeleteTag(string name) => Run(() => Tag(name).Delete());

    private HmiTagTable Table(string name) =>
        _software.TagTables.Find(name) ?? throw new HmiPanelException("the tag table " + name + " is not on the panel any more");

    private HmiTag Tag(string name) =>
        HmiReader.FindTag(_software, name) ?? throw new HmiPanelException("the tag " + name + " is not on the panel any more");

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

    private static Exception Translate(Exception ex)
    {
        if (ex is HmiPanelException) return ex;
        var inner = ex;
        while (inner.InnerException != null) inner = inner.InnerException;
        return new HmiPanelException(HmiRefusal.LastLine(inner.Message), PortalGone(ex), ex);
    }
}
#endif
