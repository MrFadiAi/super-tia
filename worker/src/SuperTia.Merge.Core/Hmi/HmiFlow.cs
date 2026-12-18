using SuperTia.Merge.Config;
using SuperTia.Merge.Window;
using SuperTia.Merge.Service;

namespace SuperTia.Merge.Hmi;

/// <summary>A panel whose tags differ from the other panels: a possible source of a roll-out.</summary>
public sealed class HmiCandidate
{
    public string Hmi { get; set; } = "";

    /// <summary>How many tags this panel has that most other panels lack.</summary>
    public int Extra { get; set; }

    /// <summary>How many tags differ from the version most other panels have, or that it lacks while most have them.</summary>
    public int Different { get; set; }
}

/// <summary>
/// The course of the window for HMI tags, without the window: what is shown in which state, which actions are
/// allowed, and what happens on each click. It has the shape of <see cref="WindowFlow"/> for the PLCs; every
/// rule is tested with a fake engine.
/// </summary>
public sealed partial class HmiFlow
{
    private const int SearchAttempts = 5;

    private readonly IHmiEngine _engine;
    private string _stateDir;
    private readonly Func<string> _newPlanId;
    private readonly Action<string> _log;
    private readonly object _runLogGate = new();
    private readonly List<string> _runLog = new();
    private readonly Dictionary<int, string> _readNames = new();
    private WindowSettings _settings;
    private HmiReading? _reading;
    private HmiPlan? _plan;

    public HmiFlow(IHmiEngine engine, TiaMergeConfig config, string stateDir, Func<string> newPlanId, Action<string>? log = null)
    {
        _engine = engine;
        _stateDir = stateDir;
        _newPlanId = newPlanId;
        _log = log ?? (_ => { });
        Config = config;
        Store = new HmiPlanStore(stateDir);
        _settings = WindowSettings.Load(stateDir);
    }

    /// <summary>Something the window shows changed. Raised on the worker thread during a job; a handler must not throw.</summary>
    public event Action? Changed;

    public TiaMergeConfig Config { get; private set; }
    public HmiPlanStore Store { get; private set; }
    public WindowState State { get; private set; } = WindowState.Start;

    /// <summary>What the engine is doing while the window waits; empty when nothing runs.</summary>
    public string Busy { get; private set; } = "";

    /// <summary>A message the user should read before going on (yellow).</summary>
    public string Notice { get; private set; } = "";

    /// <summary>Why the last action did not work (red). Several lines when the engine refused with several.</summary>
    public string Error { get; private set; } = "";

    public bool IsBusy => Busy.Length > 0;

    /// <summary>When the job that runs now began; null when nothing runs.</summary>
    public DateTime? JobStarted { get; private set; }

    /// <summary>The id of the job that runs now; empty when nothing runs. The screens name it, so a client that
    /// closed mid-job can find the job again and follow it (the app's roll-out panel does).</summary>
    public string JobId { get; internal set; } = "";

    /// <summary>
    /// Whether TIA Portal's allow list has exactly this program (the "Yes to all" of its question): true or false when
    /// the window could read the list, null when not. It decides what the window says while TIA Portal does not answer.
    /// </summary>
    public bool? TrustedByPortal { get; set; }

    /// <summary>The time the flow looks at while a job waits; a test puts its own here.</summary>
    public Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>
    /// Finds the settings file of a project by its name, the way the PLC window finds it. The service hands the
    /// delegate in; after a Search that found the project, its settings are taken (see
    /// <see cref="TakeSettingsOf"/>), so a project that was set up before works without naming the file again.
    /// </summary>
    public Func<string, string?>? FindSettingsFile { get; set; }

    /// <summary>The folders (settings file, state dir name) of a project path, as MergeFolders.FoldersFor gives them.
    /// Answers whether the settings in use are the project's own and where its own state folder lies.</summary>
    public Func<string, ProjectFolders>? FoldersForProject { get; set; }

    /// <summary>
    /// A hint for when TIA Portal does not answer, after 15 seconds without a first result (see <see cref="Waiting.Hint"/>).
    /// </summary>
    public string WaitHint
    {
        get
        {
            if (!IsBusy || JobStarted == null || (Now() - JobStarted.Value).TotalSeconds <= 15) return "";
            if (Progress != null || Step != null) return "";
            return Waiting.Hint(TrustedByPortal);
        }
    }

    /// <summary>Raises <see cref="Changed"/>; a handler that throws is logged and cannot reach the engine.</summary>
    private void Touch()
    {
        try { Changed?.Invoke(); }
        catch (Exception ex) { _log("a listener of the window failed: " + ex.Message); }
    }

    private void Log(string message) => _log(message);

    private void Say(string line)
    {
        _log(line);
        lock (_runLogGate) _runLog.Add(line);
    }

    /// <summary>The lines the engine reported during the job that runs or ran last.</summary>
    public IReadOnlyList<string> RunLog
    {
        get { lock (_runLogGate) return _runLog.ToList(); }
    }

    /// <summary>
    /// Runs an action as the engine's work: the window is busy while it runs, and a failure becomes the window's
    /// error instead of ending the worker.
    /// </summary>
    private void Run(string busy, Action action)
    {
        Busy = busy;
        JobStarted = DateTime.Now;
        Error = "";
        Touch();
        try
        {
            action();
        }
        catch (WindowException ex)
        {
            Error = ex.Message;
            Log("error: " + ex.Message);
        }
        catch (WindowRefusedException ex)
        {
            Error = string.Join("\n", ex.Lines);
            Log("refused: " + ex.Message);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException || ex is ConfigException)
        {
            Error = ex.Message + " Nothing was changed in the project.";
            Log("error: " + ex.Message);
        }
        catch (Exception ex)
        {
            Error = "Something unexpected went wrong: " + ex.Message + " Nothing was changed in the project.";
            Log("unexpected: " + ex);
        }
        Busy = "";
        JobStarted = null;
        Touch();
    }

    // ---- start ---------------------------------------------------------------------------------------

    public IReadOnlyList<OpenProject> Projects { get; private set; } = Array.Empty<OpenProject>();
    public OpenProject? Project { get; private set; }

    /// <summary>The TIA Portal instances that have a project open.</summary>
    public IReadOnlyList<OpenProject> ProjectChoices => Projects.Where(p => p.HasProject).ToList();

    /// <summary>The project the settings belong to, by project file name; empty when the settings name none.</summary>
    public string SettingsProjectName => Path.GetFileName(Config.ProjectPath);

    /// <summary>True when the settings do not belong to the open project: another project file name.</summary>
    public bool SettingsNeeded => Project != null && Project.HasProject
        && (SettingsProjectName.Length == 0 || !string.Equals(SettingsProjectName, Project.ProjectName, StringComparison.OrdinalIgnoreCase));

    public bool ProjectOpen => Project != null && Project.HasProject;

    /// <summary>Why "Read the HMIs" is switched off; empty (null) when it may be used.</summary>
    public string? ReadRefusal =>
        !ProjectOpen ? "No project is open in TIA Portal."
        : SettingsNeeded ? "This project is not set up for Super Tia yet: the settings are for " + (SettingsProjectName.Length > 0 ? SettingsProjectName : "no project") + "."
        : null;

    /// <summary>Waits between two questions to TIA Portal. A test puts nothing here.</summary>
    public Action Pause { get; set; } = () => System.Threading.Thread.Sleep(2000);

    /// <summary>What the window copies: <see cref="WindowSettings.CopyKinds.Plcs"/> or <see cref="WindowSettings.CopyKinds.Hmi"/>.</summary>
    public string CopyKind => _settings.CopyKind;

    /// <summary>Keeps what the window copies for this project, for the next time it is started.</summary>
    public void SetCopyKind(string kind)
    {
        _settings.CopyKind = kind;
        if (!_settings.Save(_stateDir)) Log("the choice of what to copy could not be saved: it counts for this run only");
        Touch();
    }

    /// <summary>Finds the project TIA Portal has open. Nothing is connected.</summary>
    public void Search()
    {
        if (IsBusy) return;
        Run("Searching for the project TIA Portal has open ...", () =>
        {
            IReadOnlyList<OpenProject> found;
            OpenProject? named;
            for (var attempt = 1; ; attempt++)
            {
                found = _engine.FindProjects();
                named = found.FirstOrDefault(p => p.HasProject && Config.ProjectPath.Length > 0 && PathUtil.SamePath(p.ProjectPath, Config.ProjectPath));
                if (named != null || Config.ProjectPath.Length == 0 || attempt >= SearchAttempts || found.All(p => p.HasProject)) break;
                Pause();
            }
            Projects = found;
            var withProject = found.Where(p => p.HasProject).ToList();
            var withWindow = withProject.Where(p => p.WithUserInterface).ToList();
            Project = named ?? (withProject.Count == 1 ? withProject[0] : withWindow.Count == 1 ? withWindow[0] : withProject.FirstOrDefault());
            MergeFolders.RememberProject(Project?.ProjectPath);
            var notice = Projects.Count == 0
                ? "No TIA Portal is running. Open your project in TIA Portal, then click Search again."
                : withProject.Count == 0 ? "TIA Portal is open, but no project is open. Open your project in TIA Portal, then click Search again." : "";
            notice = WithInterrupted(notice);
            Notice = notice;
            State = WindowState.Start;
        });
        // After the run: UseSettings refuses while the flow is busy, so the project's settings are taken here.
        TakeSettingsOf(Project);
    }

    /// <summary>The line about a copy of HMI tags that was interrupted, before the other notices.</summary>
    private string WithInterrupted(string notice)
    {
        if (Config.ProjectPath.Length == 0) return notice;
        HmiRecord? interrupted;
        // Only a panel the interrupted copy wrote to can be put back; one it wrote nothing to is not named.
        try { interrupted = Store.List(Config.ProjectPath).FirstOrDefault(r => r.Panels.Any(p => p.State.StartsWith("interrupted", StringComparison.Ordinal) && p.CanUndo)); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return notice; }
        if (interrupted == null) return notice;
        var text = "The copy of HMI tags of " + WindowFlow.When(interrupted.CreatedUtc) + " (" + interrupted.Source + ") was interrupted."
            + " Click 'Undo an earlier copy' to put those panels back as they were.";
        return notice.Length > 0 ? text + "\n" + notice : text;
    }

    /// <summary>He chose another TIA Portal instance from the list.</summary>
    public void SelectProject(OpenProject project)
    {
        if (IsBusy) return;
        Project = ProjectChoices.FirstOrDefault(p => p.ProcessId == project.ProcessId && PathUtil.SamePath(p.ProjectPath, project.ProjectPath)) ?? project;
        MergeFolders.RememberProject(Project?.ProjectPath);
        Notice = Notice.StartsWith("The copy of HMI tags", StringComparison.Ordinal) ? "" : Notice;
        Error = "";
        Touch();
        // After the run: UseSettings refuses while the flow is busy, so the chosen project's settings are taken here.
        TakeSettingsOf(Project);
    }

    /// <summary>
    /// Takes the settings of the project that was just found, the way the PLC window does: the file of the project
    /// (via <see cref="FindSettingsFile"/>) when the flow's own settings are not that project's. Nothing happens when
    /// the file is missing or cannot be read; the flow then keeps what it has.
    /// </summary>
    private void TakeSettingsOf(OpenProject? project)
    {
        if (project == null || FindSettingsFile == null) return;
        if (Config.ProjectPath.Length > 0 && PathUtil.SamePath(Config.ProjectPath, project.ProjectPath)) return;
        string? file;
        try
        {
            file = FindSettingsFile(project.ProjectPath);
        }
        catch (Exception ex)
        {
            Log("The settings file of this project could not be looked for: " + ex.Message);
            return;
        }
        if (file == null || (Config.ConfigFilePath.Length > 0 && PathUtil.SamePath(file, Config.ConfigFilePath))) return;
        try
        {
            // The rules follow the settings file; the state stays in the project's own folder when the rules
            // are borrowed, so the lending project's window rules and readings are untouched.
            var own = FoldersForProject?.Invoke(project.ProjectPath);
            UseSettings(TiaMergeConfig.Load(file), own != null && !PathUtil.SamePath(file, own.SettingsFile)
                ? Path.Combine(MergeFolders.ProjectFolder(project.ProjectPath), MergeFolders.StateDirName)
                : null);
            Log("Settings file of this project taken: " + file);
        }
        catch (Exception ex) when (ex is ConfigException || ex is IOException || ex is UnauthorizedAccessException)
        {
            Log("The settings file " + file + " could not be used: " + ex.Message);
        }
    }

    /// <summary>Uses another settings file for the open project (he chose it in a file dialog). A config that
    /// names no project is ignored when real settings are held: the service's sync (MergeService.SyncHmi) hands
    /// the bootstrap settings over before every hmi action, and that must not wipe the settings the flow found
    /// for its project through <see cref="TakeSettingsOf"/>.</summary>
    public void UseSettings(TiaMergeConfig config, string? stateDir = null)
    {
        if (IsBusy) return;
        if (config.ProjectPath.Length == 0 && Config.ProjectPath.Length > 0) return;
        Config = config;
        _stateDir = stateDir ?? config.ResolveStateDir();
        Store = new HmiPlanStore(_stateDir);
        _settings = WindowSettings.Load(_stateDir);
        _reading = null;
        _plan = null;
        Notice = "";
        Error = "";
        Touch();
    }

    // ---- reading -------------------------------------------------------------------------------------

    /// <summary>How far the reading is: which panel (the nth of all).</summary>
    public HmiProgress? Progress { get; private set; }

    /// <summary>The panels that are read, in the order they were read.</summary>
    public IReadOnlyList<string> ReadingDone =>
        Progress == null ? _readNames.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToList()
            : _readNames.Where(pair => pair.Key < Progress.Index).OrderBy(pair => pair.Key).Select(pair => pair.Value).ToList();

    /// <summary>The last reading; null before the first.</summary>
    public HmiReading? Reading => _reading;

    public DateTime? ReadAt { get; private set; }

    /// <summary>True when the project has changes that are not saved in TIA Portal. The window never copies into such a project.</summary>
    public bool ProjectModified { get; private set; }

    /// <summary>
    /// Connects to the project (the first connection of the window), reads the connections and the tags of every
    /// Unified panel and names the panels that differ from the others. Nothing is written to the project.
    /// </summary>
    public void Read()
    {
        if (IsBusy) return;
        var project = Project;
        if (project == null || !project.HasProject) return;
        if (ReadRefusal != null)
        {
            Error = ReadRefusal;
            Touch();
            return;
        }
        State = WindowState.Reading;
        Progress = null;
        _readNames.Clear();
        lock (_runLogGate) _runLog.Clear();
        Run("Reading the HMIs of " + project.ProjectName + " from TIA Portal ...", () =>
        {
            var reading = _engine.Read(project.ProjectPath, HmiReadingStore.Root(_stateDir), p =>
            {
                if (p.Index > 0) _readNames[p.Index] = p.Hmi;
                Progress = new HmiProgress { Hmi = p.Hmi, Index = p.Index, Total = p.Total };
                Touch();
            });
            Progress = null;
            Adopt(reading);
        });
        // A reading that did not finish leaves nothing to show: back to the start, with the reason.
        if (State == WindowState.Reading) State = WindowState.Start;
        Touch();
    }

    /// <summary>
    /// Takes a reading as the one to work on: everything Read does after the engine gave it. For a test on the
    /// project copy that changes something after the reading and must not read again.
    /// </summary>
    public void Adopt(HmiReading reading)
    {
        _reading = reading;
        ReadAt = DateTime.Now;
        ProjectModified = reading.IsModified;
        // The state folder must not grow with every reading: the oldest ones go.
        foreach (var name in HmiReadingStore.Prune(_stateDir)) Log("removed an old reading of the HMIs: " + name);
        _plan = null;
        ClearTicks();
        Candidates = HmiCandidates.Find(reading);
        Source = null;
        Notice = "";
        if (reading.Hmis.Count == 0)
        {
            Notice = "This project has no HMI that Super Tia can read (a WinCC Unified panel).";
            State = WindowState.Start;
        }
        else if (Candidates.Count == 0)
        {
            Notice = "All HMIs have the same tags. Change one HMI in TIA Portal, save, and read again.";
            State = WindowState.Start;
        }
        else
        {
            Source = Candidates[0];
            State = WindowState.Pick;
        }
    }

    /// <summary>Asks TIA Portal whether the project is saved now. One short connection, only because he clicked.</summary>
    public void CheckSaved()
    {
        if (IsBusy) return;
        var project = Project;
        if (project == null || !project.HasProject) return;
        Run("Checking whether the project is saved ...", () => ProjectModified = _engine.HasUnsavedChanges(project.ProjectPath));
    }
}
