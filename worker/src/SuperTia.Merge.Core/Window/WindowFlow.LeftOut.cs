namespace SuperTia.Merge.Window;

public sealed partial class WindowFlow
{
    // ---- objects that are always left out from this PLC ------------------------------------------------

    /// <summary>
    /// The rules of the PLC with the change for the objects of the list, as the window shows them now.
    /// Replaced and never changed: the window thread reads it while a job runs, and only the worker
    /// replaces it. The dictionary of the settings is touched by the worker alone.
    /// </summary>
    private IReadOnlyList<string> _rulesOfSource = Array.Empty<string>();

    /// <summary>The rules of the PLC with the change for the objects of the list, as the settings keep them now.</summary>
    private IReadOnlyList<string> RulesOfSource() =>
        _settings.LeftOutFrom(Source!.Plc).Where(n => _allObjects.Any(o => Same(o.Name, n))).ToList();

    /// <summary>
    /// True for an object of the list when a rule leaves it out every time he copies from the PLC with the
    /// change. He can still tick it for one copy. The rules of other PLCs do not count here.
    /// </summary>
    public bool IsAlwaysLeftOut(string objectName) => _rulesOfSource.Any(n => Same(n, objectName));

    /// <summary>The objects of the list that a rule leaves out now: they have a rule and are not ticked.</summary>
    public IReadOnlyList<string> LeftOutByRule =>
        _objects.Where(o => _untickedObjects.Contains(o.Name) && IsAlwaysLeftOut(o.Name)).Select(o => o.Name).ToList();

    /// <summary>
    /// From now on the object is always left out when he copies from the PLC with the change: the rule goes
    /// into the settings file. Now it is ticked off at once. Only for an object of the list.
    /// </summary>
    public void AlwaysLeaveOut(string objectName)
    {
        if (IsBusy || Source == null || _objects.All(o => !Same(o.Name, objectName))) return;
        Run("Making the plan ...", () =>
        {
            var objects = _settings.LeftOutFrom(Source.Plc).ToList();
            if (!objects.Contains(objectName, StringComparer.OrdinalIgnoreCase)) objects.Add(objectName);
            _settings.SetLeftOutFrom(Source.Plc, objects);
            SaveLeftOut("the rule to leave " + objectName + " out from " + Source.Plc);
            UntickedWith(objectName, unticked: true);
            _rulesOfSource = RulesOfSource();
            RefreshPlan();
        });
    }

    /// <summary>
    /// The rule is gone: the object is copied again from now on. Ticked again, unless the window has a reason
    /// of its own not to tick it.
    /// </summary>
    public void CopyAgainFromNowOn(string objectName)
    {
        if (IsBusy || Source == null || _objects.Count == 0) return;
        Run("Making the plan ...", () =>
        {
            _settings.SetLeftOutFrom(Source.Plc, _settings.LeftOutFrom(Source.Plc).Where(n => !Same(n, objectName)).ToList());
            SaveLeftOut("that " + objectName + " is copied again from " + Source.Plc);
            if (!MinorityObjects.Contains(objectName, StringComparer.OrdinalIgnoreCase)) UntickedWith(objectName, unticked: false);
            _rulesOfSource = RulesOfSource();
            RefreshPlan();
        });
    }

    /// <summary>
    /// A new unticked set with the object in or out, which replaces the old one. The old set is left as it is,
    /// so the window thread can keep reading it while this runs.
    /// </summary>
    private void UntickedWith(string objectName, bool unticked) =>
        _untickedObjects = SetWith(_untickedObjects, unticked ? objectName : null, unticked ? null : objectName);

    /// <summary>
    /// A new set with one name in and the other out. The old set is left as it is, so the window thread can
    /// keep reading it while a new one is made.
    /// </summary>
    private static HashSet<string> SetWith(HashSet<string> set, string? add, string? remove)
    {
        var copy = new HashSet<string>(set, StringComparer.OrdinalIgnoreCase);
        if (add != null) copy.Add(add);
        if (remove != null) copy.Remove(remove);
        return copy;
    }

    /// <summary>
    /// Writes the rules to the settings file. When that fails, the change counts for this run only, and the
    /// log says which change.
    /// </summary>
    private void SaveLeftOut(string change)
    {
        if (!_settings.Save(_store.StateDir)) Log(change + " could not be saved: it counts for this run only");
    }
}
