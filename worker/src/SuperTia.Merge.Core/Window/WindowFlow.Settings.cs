using SuperTia.Merge.Config;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Window;

/// <summary>Why the settings screen is open.</summary>
public enum SettingsMode
{
    /// <summary>The project has no settings: the groups are made, and the first reading follows.</summary>
    NewProject,

    /// <summary>After a reading of a project that was set up here: which objects hold each PLC's own values.</summary>
    OwnValues,

    /// <summary>"Change" on the start screen: everything can be changed.</summary>
    Change
}

/// <summary>
/// The course of the settings screen: which PLCs belong together and which objects are never written. Part of
/// <see cref="WindowFlow"/>; what decides is in <see cref="PlcGroups"/>, <see cref="SettingsDraft"/> and
/// <see cref="OwnValues"/> (design of 1 December 2026). No settings file is written before a Save action.
/// </summary>
public sealed partial class WindowFlow
{
    private SettingsDraft? _draft;

    /// <summary>Why the settings screen is open; null when it is not open.</summary>
    public SettingsMode? SettingsOpenedAs { get; private set; }

    /// <summary>
    /// Looks for the settings file of a project: gives the path of a file that is the settings of the project with
    /// that project file name, or null. The window program fills this in; a test can put its own here.
    /// </summary>
    public Func<string, string?>? FindSettingsFile { get; set; }

    /// <summary>The folder where the settings file of a project that is set up here is written. The window program fills this in.</summary>
    public string SettingsFolder { get; set; } = "";

    /// <summary>
    /// Where a project that is set up here gets its settings file, and the state folder named in that file. The
    /// program fills this in when every project has a folder of its own (Super Tia: one folder per project with
    /// settings.json and "state" next to it). Null: the file is tiamerge-&lt;project&gt;.json in
    /// <see cref="SettingsFolder"/> with a state folder of its own next to it (the window program of TiaMerge).
    /// </summary>
    public Func<string, ProjectFolders>? FoldersForProject { get; set; }

    /// <summary>Every PLC of the project as the engine named it, in name order; empty until they are looked up.</summary>
    public IReadOnlyList<PlcInfo> ProjectPlcs { get; private set; } = Array.Empty<PlcInfo>();

    public IReadOnlyList<SettingsGroup> Groups => _draft?.Groups ?? Array.Empty<SettingsGroup>();

    public IReadOnlyList<string> Ungrouped => _draft?.Ungrouped ?? Array.Empty<string>();

    /// <summary>Why the settings cannot be saved now; empty when they can.</summary>
    public string SettingsProblem => _draft?.Problem ?? "";

    /// <summary>Whether an object is never written in the group with that number on the screen.</summary>
    public bool IsProtected(int group, string objectName) => _draft != null && _draft.IsProtected(group, objectName);

    /// <summary>
    /// Opens the settings screen. For a project without settings the PLCs are looked up and groups are proposed
    /// from their names; with settings, the groups of the file are shown to change them. The screen is there at
    /// once and says that it looks up the PLCs. Did TIA Portal not answer, then the window is back on the start
    /// screen with the reason.
    /// </summary>
    public void OpenSettings()
    {
        if (IsBusy || !ProjectOpen) return;
        var mode = SettingsNeeded ? SettingsMode.NewProject : SettingsMode.Change;
        var file = Config;
        SettingsOpenedAs = mode;
        _draft = null;
        ProjectPlcs = Array.Empty<PlcInfo>();
        // What the start screen had to say (a reading that gave nothing to copy, settings that were saved) does not belong here.
        Notice = "";
        Error = "";
        // The screen is there before the window hears anything, so that the first thing it draws is the screen
        // that waits for the PLCs (Run tells the window that the engine works).
        State = WindowState.Settings;
        Run("Looking up the PLCs of the project ...", () =>
        {
            ProjectPlcs = _engine.ListPlcs(Project!.ProjectPath).OrderBy(p => p.Plc, StringComparer.OrdinalIgnoreCase).ToList();
            _draft = mode == SettingsMode.NewProject ? SettingsDraft.Proposed(PlcNames()) : SettingsDraft.From(file, PlcNames());
            Touch();
        });
        // The PLCs could not be looked up: the screen has nothing to show, back to the start with the reason.
        if (State == WindowState.Settings && _draft == null)
        {
            State = WindowState.Start;
            SettingsOpenedAs = null;
            Touch();
        }
    }

    private List<string> PlcNames() => ProjectPlcs.Select(p => p.Plc).ToList();

    /// <summary>
    /// The second step of setting a project up, after a reading: the groups as the settings have them now, and
    /// above all the objects that hold each PLC's own values.
    /// </summary>
    private void ShowOwnValues()
    {
        // A PLC in no group is not in a reading; it is known when the PLCs were looked up in this run.
        var names = ProjectPlcs.Count > 0 ? PlcNames() : _snapshot!.Plcs.Select(p => p.Plc).ToList();
        _draft = SettingsDraft.From(Config, names);
        // What holds each PLC's own values is proposed and ticked: he confirms with "Save and go on".
        var ticked = _draft;
        for (var group = 0; group < _draft.Groups.Count; group++)
        {
            var family = FamilyRead(group);
            if (family == null) continue;
            var place = group;
            var objects = OwnValues.ObjectsOf(family, _snapshot!, name => _draft!.IsProtected(place, name)).Select(o => o.Name).ToList();
            foreach (var own in OwnValues.Propose(family, _snapshot!)) ticked = ticked.Protect(place, own.Name, on: true, objects);
        }
        _draft = ticked;
        SettingsOpenedAs = SettingsMode.OwnValues;
        Notice = "";
        Error = "";
        State = WindowState.Settings;
    }

    // ---- changing what is on the screen -----------------------------------------------------------------------------

    /// <summary>Changes the draft; false when the screen is not open or the engine works.</summary>
    private bool Edit(Func<SettingsDraft, SettingsDraft> change)
    {
        if (IsBusy || State != WindowState.Settings || _draft == null) return false;
        _draft = change(_draft);
        Error = "";
        Touch();
        return true;
    }

    /// <summary>
    /// Changes the groups. Not in the second step of setting a project up: the reading that is on the screen
    /// belongs to the groups as they are, and the window goes on with that reading. Groups are changed with
    /// "Change" on the start screen; that drops the reading.
    /// </summary>
    private bool EditGroups(Func<SettingsDraft, SettingsDraft> change) =>
        SettingsOpenedAs == SettingsMode.OwnValues ? false : Edit(change);

    /// <summary>Puts a PLC in the group with that number on the screen, or in no group when it is null.</summary>
    public void MovePlc(string plc, int? group) => EditGroups(draft => draft.MovePlc(plc, group));

    public void RenameGroup(int group, string newName) => EditGroups(draft => draft.RenameGroup(group, newName));

    public void NewGroup() => EditGroups(draft => draft.AddGroup());

    public void RemoveGroup(int group) => EditGroups(draft => draft.RemoveGroup(group));

    /// <summary>Ticks or unticks an object of a group: never written on any PLC, or not that any more.</summary>
    public void ToggleProtected(int group, string objectName, bool on) => Edit(draft =>
        draft.Protect(group, objectName, on, ObjectsOfGroup(group).Select(o => o.Name).ToList()));

    // ---- what the reading says ----------------------------------------------------------------------------------------

    /// <summary>The objects that seem to hold each PLC's own values in a group, with how many versions. Needs a reading.</summary>
    public IReadOnlyList<OwnValue> OwnValuesOf(int group)
    {
        var family = FamilyRead(group);
        return family == null || _snapshot == null ? Array.Empty<OwnValue>() : OwnValues.Propose(family, _snapshot);
    }

    /// <summary>The objects of a group as the reading has them, to tick; what is protected stands first. Needs a reading.</summary>
    public IReadOnlyList<GroupObject> ObjectsOfGroup(int group)
    {
        var family = FamilyRead(group);
        return family == null || _snapshot == null
            ? Array.Empty<GroupObject>()
            : OwnValues.ObjectsOf(family, _snapshot, name => _draft != null && _draft.IsProtected(group, name));
    }

    /// <summary>
    /// The family as the file and the reading name it: a group comes from a family of the file, under its first
    /// name. A group that is new has no reading yet.
    /// </summary>
    private FamilyConfig? FamilyRead(int group)
    {
        if (_draft == null || group < 0 || group >= _draft.Groups.Count) return null;
        var first = _draft.Groups[group].OriginalName;
        return first.Length == 0 ? null : Config.GetFamily(first);
    }

    // ---- saving -------------------------------------------------------------------------------------------------------

    /// <summary>True when the screen is open in this mode with a draft, and the engine is not working.</summary>
    private bool Editing(SettingsMode mode) => !IsBusy && State == WindowState.Settings && SettingsOpenedAs == mode && _draft != null;

    /// <summary>True, and the reason in Error, when the draft cannot be saved.</summary>
    private bool HasProblem()
    {
        if (_draft!.Problem.Length == 0) return false;
        Error = _draft.Problem;
        Touch();
        return true;
    }

    /// <summary>
    /// Writes the draft as the settings file and makes that file the settings in use. False when that did not work:
    /// the reason is in Error and nothing changed. keepReading: the last reading stays (its groups are the ones of
    /// the file as they are now); else what was read and planned belongs to the settings of before and is dropped.
    /// </summary>
    private bool WriteDraft(string path, TiaMergeConfig basis, bool keepReading)
    {
        var snapshot = _snapshot;
        var known = _known;
        var snapshotDir = SnapshotDir;
        var projectState = ProjectState;
        var readAt = ReadAt;
        var summary = ReadingSummary;
        try
        {
            var config = _draft!.ToConfig(basis, Project!.ProjectPath);
            // The folder is there as a rule (the one of the settings that were found, or the one of the program); not when neither was.
            var folder = Path.GetDirectoryName(Path.GetFullPath(path));
            if (folder != null && folder.Length > 0) Directory.CreateDirectory(folder);
            config.Save(path);
            TakeSettings(TiaMergeConfig.Load(path));
            Log("Settings file written: " + path);
            Error = "";
        }
        catch (Exception ex) when (ex is ConfigException || ex is IOException || ex is UnauthorizedAccessException)
        {
            Error = "The settings file could not be written: " + ex.Message + " Nothing was changed.";
            return false;
        }
        if (keepReading)
        {
            _snapshot = snapshot;
            _known = known;
            SnapshotDir = snapshotDir;
            ProjectState = projectState;
            ReadAt = readAt;
            ReadingSummary = summary;
        }
        return true;
    }

    /// <summary>Keeps what the window remembers; when that fails, it counts for this run only.</summary>
    private void Remember()
    {
        if (!_settings.Save(_store.StateDir)) Log("what the window remembers could not be saved: it counts for this run only");
    }

    /// <summary>
    /// Saves the groups of a project without settings: the file of the project is written, it becomes the settings
    /// in use, and the first reading starts. After that reading the screen comes back for the objects that hold
    /// each PLC's own values.
    /// </summary>
    public void SaveGroups(bool replaceExisting = false)
    {
        if (!Editing(SettingsMode.NewProject)) return;
        var file = SettingsFileToWrite;
        if (file == null || HasProblem()) return;
        if (!replaceExisting && SettingsFileExists)
        {
            Error = Path.GetFileName(file) + " exists already. Nothing was written.";
            Touch();
            return;
        }
        var name = Project!.ProjectName;
        var folders = FoldersForProject?.Invoke(Project.ProjectPath);
        if (!WriteDraft(file, new TiaMergeConfig { StateDir = folders?.StateDir ?? SettingsFiles.StateFolderOf(name) }, keepReading: false))
        {
            Touch();
            return;
        }
        // Step 2 (the objects with own values) comes when the first reading is done, also when the window is closed before.
        _settings.OwnValuesStepOf = name;
        Remember();
        Read();
    }

    /// <summary>
    /// The second step: what is ticked is never written on any PLC. The file is written again and the window goes
    /// on to "Which PLC has the change?".
    /// </summary>
    public void SaveOwnValues()
    {
        if (!Editing(SettingsMode.OwnValues) || HasProblem()) return;
        if (!WriteDraft(Config.ConfigFilePath, Config, keepReading: true))
        {
            Touch();
            return;
        }
        _settings.OwnValuesStepOf = "";
        Remember();
        _draft = null;
        SettingsOpenedAs = null;
        FindCandidates();
        AfterReading();
        Touch();
    }

    /// <summary>The second step is left out: nothing of it is saved, and the window goes on.</summary>
    public void SkipOwnValues()
    {
        if (!Editing(SettingsMode.OwnValues)) return;
        _settings.OwnValuesStepOf = "";
        Remember();
        _draft = null;
        SettingsOpenedAs = null;
        AfterReading();
        Touch();
    }

    /// <summary>Writes the changed settings into the file in use. The window is back on the start screen.</summary>
    public void SaveSettings()
    {
        if (!Editing(SettingsMode.Change) || HasProblem()) return;
        // The project's own folder file, never the inherited file another project shares: two projects with
        // the same file name would otherwise overwrite each other's rules. WriteDraft takes the written file,
        // so the rules of the project live in its own folder from the first save on.
        var target = FoldersForProject?.Invoke(Project!.ProjectPath)?.SettingsFile ?? Config.ConfigFilePath;
        if (!WriteDraft(target, Config, keepReading: false))
        {
            Touch();
            return;
        }
        _draft = null;
        SettingsOpenedAs = null;
        State = WindowState.Start;
        Notice = "The settings are saved. Read the PLCs again: the last reading belongs to the groups of before.";
        Touch();
    }

    // ---- the file -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// The file that Save writes: for a project without settings a new file for it in <see cref="SettingsFolder"/>;
    /// with settings the file in use. Null when no project is open.
    /// </summary>
    public string? SettingsFileToWrite => !ProjectOpen ? null
        : FoldersForProject?.Invoke(Project!.ProjectPath)?.SettingsFile ?? SettingsFiles.ForProject(SettingsFolder, Project!.ProjectName);

    /// <summary>
    /// True when the file a new project gets exists already. It was made in another way and is not the settings of
    /// this project, or it would have been found: replacing it is asked.
    /// </summary>
    public bool SettingsFileExists =>
        SettingsFileToWrite != null && File.Exists(SettingsFileToWrite) && Config.ConfigFilePath.Length > 0
            ? !PathUtil.SamePath(SettingsFileToWrite, Config.ConfigFilePath)
            : SettingsFileToWrite != null && File.Exists(SettingsFileToWrite);
}

/// <summary>
/// Where a project that is set up in the window gets its settings: the file, and the state folder the file names
/// (a relative path, relative to the file). See <see cref="WindowFlow.FoldersForProject"/>.
/// </summary>
public sealed class ProjectFolders
{
    public ProjectFolders(string settingsFile, string stateDir)
    {
        SettingsFile = settingsFile;
        StateDir = stateDir;
    }

    public string SettingsFile { get; }

    /// <summary>The "stateDir" written into the settings file; relative to the folder of the file.</summary>
    public string StateDir { get; }
}
