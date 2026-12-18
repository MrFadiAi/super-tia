using SuperTia.Merge.Config;
using SuperTia.Merge.Service;
using SuperTia.Merge.Model;
using SuperTia.Merge.Planning;

namespace SuperTia.Merge.Window;

public enum WindowState
{
    /// <summary>Shows the project TIA Portal has open. Nothing is connected.</summary>
    Start,

    /// <summary>Makes or changes the settings of the project: which PLCs belong together, what is never written.</summary>
    Settings,
    Reading,
    /// <summary>Asks which PLC has the change.</summary>
    Pick,
    /// <summary>Shows all PLCs of one group next to each other.</summary>
    Grid,
    /// <summary>Shows what will change; the copy starts here.</summary>
    Review,
    Copying,
    Result,
    /// <summary>Lists earlier copies.</summary>
    Undo,
    Undoing
}

/// <summary>What the window asks before it writes anything.</summary>
public sealed class WindowConfirmation
{
    public string Title { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>The button that goes on, for example "Copy to 21 PLCs".</summary>
    public string YesButton { get; set; } = "";

    /// <summary>The button that goes back; "No" unless the question says otherwise ("Keep running").</summary>
    public string NoButton { get; set; } = "No";
}

/// <summary>
/// The course of the window, without the window: what is shown in which state, which actions are allowed,
/// and what happens on each click. The real window calls the actions on its worker thread and draws
/// the state; a test calls them with a fake engine. Nothing here knows WPF or TIA Portal.
///
/// The actions block while the engine works and are called on one thread (the worker). While the job of a
/// screen runs (reading, copying, undoing), only <see cref="Busy"/>, <see cref="JobStarted"/>,
/// <see cref="Reading"/>, <see cref="Step"/>, <see cref="RunLog"/> and the counters change; the window thread
/// reads those. A screen that is not the screen of a job is drawn again also while a short job runs, so what
/// it reads there is replaced and never changed in place. <see cref="Changed"/> is raised after every change,
/// on the thread that made it.
/// </summary>
public sealed partial class WindowFlow
{
    private readonly IWindowEngine _engine;
    private PlanStore _store;
    private readonly Func<string> _newPlanId;
    private readonly Action<string> _log;
    private readonly object _runLogGate = new();
    private readonly List<string> _runLog = new();
    /// <summary>
    /// The PLCs that are read so far, by their number. It is never changed: a new dictionary with the name in it
    /// replaces the old one each time, so the window thread can go through the old one while the reading runs.
    /// </summary>
    private Dictionary<int, string> _readNames = new();
    private Snapshot? _snapshot;
    private WindowSettings _settings = new();

    /// <summary>How many PLCs every group had in the last reading; the start screen shows it next to the group.</summary>
    private Dictionary<string, int> _known = new(StringComparer.OrdinalIgnoreCase);

    public WindowFlow(IWindowEngine engine, TiaMergeConfig config, string stateDir, Func<string> newPlanId, Action<string>? log = null)
    {
        _engine = engine;
        _store = new PlanStore(stateDir);
        _newPlanId = newPlanId;
        _log = log ?? (_ => { });
        Config = config;
        _settings = WindowSettings.Load(_store.StateDir);
    }

    /// <summary>Something the window shows changed. Raised on the worker thread during a job; a handler must not throw.</summary>
    public event Action? Changed;

    public TiaMergeConfig Config { get; private set; }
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
    /// A hint for when TIA Portal does not answer, after 15 seconds without a first result (see <see cref="Waiting.Hint"/>).
    /// </summary>
    public string WaitHint
    {
        get
        {
            if (!IsBusy || JobStarted == null || (Now() - JobStarted.Value).TotalSeconds <= 15) return "";
            if (Reading != null || Step != null) return "";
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

    private static bool Same(string? a, string? b) => string.Equals(a ?? "", b ?? "", StringComparison.OrdinalIgnoreCase);

    internal static string Count(int count, string thing) => count + " " + thing + (count == 1 ? "" : "s");

    /// <summary>"26-11 14:40" from a time as the plans and journals keep it ("2026-11-26T13:40:00Z"), in local time.</summary>
    public static string When(string utc)
    {
        if (!DateTime.TryParse(utc, null, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var time)) return utc;
        return time.ToLocalTime().ToString("dd-MM HH:mm");
    }

    /// <summary>"25-11-2026 14:30" from the modification date of an object ("2026-11-25 14:30:15").</summary>
    public static string Day(string modified) =>
        modified.Length >= 16 ? modified.Substring(8, 2) + "-" + modified.Substring(5, 2) + "-" + modified.Substring(0, 4) + " " + modified.Substring(11, 5) : modified;

    // ---- start ---------------------------------------------------------------------------------------

    public IReadOnlyList<OpenProject> Projects { get; private set; } = Array.Empty<OpenProject>();
    public OpenProject? Project { get; private set; }

    /// <summary>The TIA Portal instances that have a project open.</summary>
    public IReadOnlyList<OpenProject> ProjectChoices => Projects.Where(p => p.HasProject).ToList();

    /// <summary>An earlier copy that stopped in the middle of a PLC, or whose undo did not finish. Offered for undo at the start.</summary>
    public SyncRecord? InterruptedCopy { get; private set; }

    /// <summary>
    /// True when the project has earlier copies that can still be undone: the start screen then offers the
    /// way there (a copy that failed halfway says to undo it — the way must be on the screen that says so).
    /// Costs one directory listing; a store that cannot be read answers false.
    /// </summary>
    public bool HasUndoableCopies
    {
        get
        {
            if (!ProjectOpen || IsBusy) return false;
            try
            {
                return _store.ListSyncs().Any(r => Project == null || PathUtil.SamePath(r.ProjectPath, Project!.ProjectPath));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                return false;
            }
        }
    }

    /// <summary>The project the settings belong to, by project file name; empty when the settings name none.</summary>
    public string SettingsProjectName => Path.GetFileName(Config.ProjectPath);

    /// <summary>True when the settings do not belong to the open project: another project file name.</summary>
    public bool SettingsNeeded => Project != null && Project.HasProject
        && (SettingsProjectName.Length == 0 || !string.Equals(SettingsProjectName, Project.ProjectName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The settings file in use when it is not the project's own folder file: the rules of another project
    /// folder (the same file name in a sister project) are running this project. Empty when the file in use is
    /// the project's own, when no settings are in use, or when the settings name another file name (the setup
    /// flow is the answer there). The settings screen shows it, and a save in Change mode writes the project's
    /// own file, after which the other project's rules no longer reach this one.
    /// </summary>
    public string SettingsInUseFrom
    {
        get
        {
            if (!ProjectOpen || SettingsNeeded || Config.ConfigFilePath.Length == 0) return "";
            var own = FoldersForProject?.Invoke(Project!.ProjectPath)?.SettingsFile;
            return own != null && PathUtil.SamePath(Config.ConfigFilePath, own) ? "" : Config.ConfigFilePath;
        }
    }

    public bool ProjectOpen => Project != null && Project.HasProject;

    /// <summary>Why "Read the PLCs" is switched off; empty (null) when it may be used.</summary>
    public string? ReadRefusal =>
        !ProjectOpen ? "No project is open in TIA Portal."
        : SettingsNeeded ? "This project is not set up for Super Tia yet: the settings are for " + (SettingsProjectName.Length > 0 ? SettingsProjectName : "no project") + "."
        // Only when the settings name groups: without groups every PLC is read as one group.
        : Config.Families.Count > 0 && FamiliesToRead.Count == 0 ? "Tick at least one group to read."
        : null;

    /// <summary>What the settings say, in one line: "2 PLC groups (platform, 24 PLCs; carrousel, 24 PLCs). Never touched: DB_LIJN".</summary>
    public string SettingsText
    {
        get
        {
            var families = Config.Families;
            var known = _snapshot?.Plcs.GroupBy(p => p.Family, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
            var groups = families.Count == 0 ? "no PLC groups"
                : families.Count + (families.Count == 1 ? " PLC group (" : " PLC groups (")
                  + string.Join("; ", families.Select(f => f.Name + (known != null && known.TryGetValue(f.Name, out var count) ? ", " + Count(count, "PLC") : ""))) + ")";
            var names = families.SelectMany(f => f.Protected).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return "Settings: " + groups + ". Never touched: " + (names.Count == 0 ? "no object" : string.Join(", ", names)) + ".";
        }
    }

    /// <summary>A PLC group of the settings as the start screen shows it: whether it is read, and how many PLCs it had in the last reading.</summary>
    public sealed class ReadChoice
    {
        public string Name { get; set; } = "";
        public bool Ticked { get; set; }
        public int Plcs { get; set; }
    }

    public IReadOnlyList<ReadChoice> ReadChoices =>
        Config.Families.Select(f => new ReadChoice
        {
            Name = f.Name, Ticked = _settings.IsTicked(f.Name), Plcs = _known.TryGetValue(f.Name, out var count) ? count : 0
        }).ToList();

    /// <summary>What the window copies: <see cref="WindowSettings.CopyKinds.Plcs"/> or <see cref="WindowSettings.CopyKinds.Hmi"/>; kept for this project.</summary>
    public string CopyKind => _settings.CopyKind;

    /// <summary>
    /// Reads the ticks and the switch again from the settings file: another window of the program (the one for
    /// the HMI tags) may have changed them while this window was hidden.
    /// </summary>
    public void ReloadSettings()
    {
        _settings = WindowSettings.Load(_store.StateDir);
        Touch();
    }

    /// <summary>Keeps what the window copies for this project, for the next time it is started.</summary>
    public void SetCopyKind(string kind)
    {
        _settings.CopyKind = kind;
        if (!_settings.Save(_store.StateDir)) Log("the choice of what to copy could not be saved: it counts for this run only");
        Touch();
    }

    /// <summary>The groups that are ticked: the ones the next reading reads.</summary>
    public IReadOnlyList<FamilyConfig> FamiliesToRead => Config.Families.Where(f => _settings.IsTicked(f.Name)).ToList();

    /// <summary>
    /// Ticks or unticks a PLC group for the reading. It is kept for this project. What was read belongs to the
    /// ticks of before and is dropped: the next reading makes it new.
    /// </summary>
    public void TickFamily(string name, bool on)
    {
        if (IsBusy) return;
        if (!Config.Families.Any(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))) return;
        _settings.UntickedFamilies = _settings.UntickedFamilies
            .Where(n => !string.Equals(n, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!on) _settings.UntickedFamilies.Add(name);
        if (!_settings.Save(_store.StateDir)) Log("the choice of PLC groups could not be saved: it counts for this run only");
        _snapshot = null;
        SnapshotDir = "";
        ReadAt = null;
        Candidates = Array.Empty<SourceCandidate>();
        Overview = null;
        Source = null;
        Notice = "";
        Error = "";
        Touch();
    }

    /// <summary>Finds the project TIA Portal has open. Nothing is connected.</summary>
    /// <summary>Waits between two questions to TIA Portal. A test puts nothing here.</summary>
    public Action Pause { get; set; } = () => System.Threading.Thread.Sleep(2000);

    /// <summary>How often TIA Portal is asked for its open projects when an instance cannot say which project it has.</summary>
    private const int SearchAttempts = 5;

    public void Search()
    {
        if (IsBusy) return;
        Run("Searching for the project TIA Portal has open ...", () =>
        {
            // A TIA Portal instance that is busy (it is opening its project, or starting something in it) cannot say which
            // project it has open. When the settings name a project that is not found and such an instance is open, it may be
            // that one: TIA Portal is asked again after a short pause, a few times.
            IReadOnlyList<OpenProject> found;
            OpenProject? named;
            for (var attempt = 1; ; attempt++)
            {
                found = _engine.FindProjects();
                named = found.FirstOrDefault(p => p.HasProject && Config.ProjectPath.Length > 0 && PathUtil.SamePath(p.ProjectPath, Config.ProjectPath));
                if (named != null || Config.ProjectPath.Length == 0 || attempt >= SearchAttempts || found.All(p => p.HasProject)) break;
                Pause();
            }
            var withProject = found.Where(p => p.HasProject).ToList();
            var withWindow = withProject.Where(p => p.WithUserInterface).ToList();
            // Several instances: the project the settings name when it is open (so that a copy next to the project itself is never
            // mistaken for it); else the only one with a window; else the first, and the window lists them to choose from.
            var chosen = named ?? (withProject.Count == 1 ? withProject[0] : withWindow.Count == 1 ? withWindow[0] : withProject.FirstOrDefault());
            // The settings found may be for another project than the one that is open: then the file of this project is taken.
            TakeSettingsOf(chosen);
            named = found.FirstOrDefault(p => p.HasProject && Config.ProjectPath.Length > 0 && PathUtil.SamePath(p.ProjectPath, Config.ProjectPath));
            Projects = found;
            Project = named ?? chosen;
            MergeFolders.RememberProject(Project?.ProjectPath);
            var notice = Projects.Count == 0
                ? "No TIA Portal is running. Open your project in TIA Portal, then click Search again."
                : withProject.Count == 0 ? "TIA Portal is open, but no project is open. Open your project in TIA Portal, then click Search again." : "";
            Notice = WithInterrupted(notice);
            State = WindowState.Start;
        });
    }

    /// <summary>
    /// Looks in the state folder in use for a copy that was interrupted, so that "Undo it" can offer it, and puts
    /// its line before the other notices of the start screen.
    /// </summary>
    private string WithInterrupted(string notice)
    {
        InterruptedCopy = _store.ListSyncs().FirstOrDefault(r => r.InterruptedOnPlc || r.Plcs.Any(p => p.RollbackInterrupted));
        if (InterruptedCopy == null) return notice;
        var wasInterrupted = "The copy of " + When(InterruptedCopy.CreatedUtc) + " (" + InterruptedCopy.SourcePlc + " to " + Count(InterruptedCopy.Targets.Count, "PLC")
            + ") was interrupted. Click 'Undo it' to put those PLCs back as they were.";
        return notice.Length > 0 ? wasInterrupted + "\n" + notice : wasInterrupted;
    }

    /// <summary>He chose another TIA Portal instance from the list.</summary>
    public void SelectProject(OpenProject project)
    {
        if (IsBusy) return;
        Project = ProjectChoices.FirstOrDefault(p => p.ProcessId == project.ProcessId && Same(p.ProjectPath, project.ProjectPath)) ?? project;
        MergeFolders.RememberProject(Project?.ProjectPath);
        // The settings in use may be for the project that was chosen before: this one has a file of its own (set up
        // or chosen once before), or it is not set up.
        TakeSettingsOf(Project);
        // The line about an interrupted copy was that of the project of before: this project has its own, or none.
        Notice = WithInterrupted("");
        Error = "";
        Touch();
    }

    /// <summary>Uses another settings file for the open project (he chose it in a file dialog).</summary>
    public void UseSettings(TiaMergeConfig config)
    {
        if (IsBusy) return;
        TakeSettings(config);
        Touch();
    }

    /// <summary>
    /// True for a demo: it keeps the state folder it started with, also when other settings are taken. The settings
    /// it takes can be those of a project somebody works in, and a demo must never write there.
    /// </summary>
    public bool KeepStateFolder { get; set; }

    /// <summary>
    /// Makes another settings file the one in use, with its state folder: what was read and planned belongs to the
    /// settings of before and is dropped. A state folder given here wins: a project that runs on the settings of
    /// another folder keeps its readings, plans, backups and window rules in its own folder, so a dated copy and
    /// its sister never write into each other's state.
    /// </summary>
    private void TakeSettings(TiaMergeConfig config, string? stateDir = null)
    {
        Config = config;
        if (!KeepStateFolder) _store = new PlanStore(stateDir ?? config.ResolveStateDir());
        _settings = WindowSettings.Load(_store.StateDir);
        _known = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        // Nothing of an earlier reading stays: also not the "read from TIA Portal at" of the header.
        _snapshot = null;
        _planCache = null;
        SnapshotDir = "";
        ProjectState = null;
        ReadAt = null;
        ReadingSummary = "";
        Candidates = Array.Empty<SourceCandidate>();
        Notice = "";
        Error = "";
    }

    /// <summary>
    /// Takes the settings file the lookup names for the open project (its own folder's file when there is one, a
    /// dated copy's settings next, then the file-name rule), when it is not the file in use already.
    /// </summary>
    private void TakeSettingsOf(OpenProject? project)
    {
        if (project == null || FindSettingsFile == null) return;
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
            // The rules follow the settings file; the state does not: a project on borrowed settings keeps its
            // readings, plans and window rules in its own folder, so the lending project's state is untouched.
            var own = FoldersForProject?.Invoke(project.ProjectPath);
            TakeSettings(TiaMergeConfig.Load(file), own != null && !PathUtil.SamePath(file, own.SettingsFile)
                ? Path.Combine(MergeFolders.ProjectFolder(project.ProjectPath), MergeFolders.StateDirName)
                : null);
            Log("Settings file of this project taken: " + file);
        }
        catch (Exception ex) when (ex is ConfigException || ex is IOException || ex is UnauthorizedAccessException)
        {
            Log("The settings file " + file + " could not be used: " + ex.Message);
        }
    }

    // ---- reading -------------------------------------------------------------------------------------

    public ProjectState? ProjectState { get; private set; }
    public Snapshot? Snapshot => _snapshot;
    public string SnapshotDir { get; private set; } = "";
    public DateTime? ReadAt { get; private set; }

    /// <summary>Tick this to export every object even when the earlier reading already has it unchanged.</summary>
    public bool ReadEverything { get; set; }

    /// <summary>What the reading took from the earlier reading, as one sentence; empty when it exported everything.</summary>
    public string ReadingSummary { get; private set; } = "";

    /// <summary>True when the project has changes that are not saved in TIA Portal. The window never copies into such a project.</summary>
    public bool ProjectModified => ProjectState?.IsModified ?? false;

    /// <summary>How far the reading is: which PLC (the nth of all), and how many objects are done.</summary>
    public SnapshotProgress? Reading { get; private set; }

    /// <summary>The PLCs that are read, in the order they were read.</summary>
    public IReadOnlyList<string> ReadingDone =>
        Reading == null ? Array.Empty<string>()
            : _readNames.Where(pair => pair.Key < Reading.PlcIndex).OrderBy(pair => pair.Key).Select(pair => pair.Value).ToList();

    /// <summary>
    /// Connects to the project (the first connection of the window), reads every PLC of the configured groups
    /// and names the PLCs that differ from the others. Nothing is written to the project.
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
        Reading = null;
        _readNames = new Dictionary<int, string>();
        ReadingSummary = "";
        // A new reading is a new question: the acceptance for a not-compiled PLC with the change does not carry over.
        _notCompiledAccepted = false;
        Run("Reading the PLCs of " + project.ProjectName + " from TIA Portal ...", ReadAllNow);
        // A reading that did not finish leaves nothing to show: back to the now empty screen with the reason.
        if (State == WindowState.Reading) State = WindowState.Start;
        Touch();
    }

    /// <summary>
    /// Compiles one PLC of the project in TIA Portal and reads the PLCs again. A PLC whose objects cannot all
    /// be read cannot be the one with the change; the compile makes the objects that the earlier reading could
    /// not read readable, and the incremental reading takes over everything that still matches the earlier
    /// reading, so only what was missing is exported. From the Pick screen.
    /// </summary>
    public void CompileAndRead(string plc)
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
        Reading = null;
        _readNames = new Dictionary<int, string>();
        ReadingSummary = "";
        Run("Compiling " + plc + " in TIA Portal ...", () =>
        {
            PlcCompileReport report;
            try
            {
                report = _engine.CompilePlc(project.ProjectPath, plc);
            }
            catch (WindowException ex)
            {
                // The compile could not run at all (TIA Portal did not answer, the name is not there). The
                // reading on the screen is still good: stay on the Pick screen with the reason.
                Error = ex.Message;
                State = WindowState.Pick;
                return;
            }
            if (report.Errors > 0 || report.State == "Error")
            {
                // The PLC is still unreadable: the screen keeps saying which objects are missing, with the
                // diagnostics of the compile so he can fix them in TIA Portal and click the button again.
                Notice = CompileNotice(plc, report);
                State = WindowState.Pick;
                return;
            }
            if (report.Warnings > 0) Busy = "TIA Portal compiled " + plc + " with " + Count(report.Warnings, "warning") + ". " + "Reading the PLCs ...";
            else Busy = "Reading the PLCs ...";
            Touch();
            // A new reading is a new question: the acceptance for a not-compiled PLC with the change does not carry over.
            _notCompiledAccepted = false;
            ReadAllNow();
            // AfterReading made its own notice (empty when all is well); the warnings of the compile are said on top of it.
            if (report.Warnings > 0)
                Notice = Notice.Length == 0
                    ? "TIA Portal compiled " + plc + " with " + Count(report.Warnings, "warning") + "."
                    : Notice + " TIA Portal compiled " + plc + " with " + Count(report.Warnings, "warning") + ".";
        });
        // The compile failed: the screen keeps the Pick screen with the diagnostics. A reading that did not
        // finish leaves nothing to show: back to the start, with the reason.
        if (State == WindowState.Reading) State = WindowState.Start;
        Touch();
    }

    /// <summary>The notice after a compile with errors: the counts and the first lines of TIA Portal.</summary>
    private static string CompileNotice(string plc, PlcCompileReport report) =>
        plc + " was compiled with " + Count(report.Errors, "error")
        + (report.Warnings > 0 ? " and " + Count(report.Warnings, "warning") : "")
        + ". Super Tia cannot read the PLC until the errors are solved in TIA Portal. "
        + string.Join(" ", report.Messages.Take(3));

    /// <summary>The reading that <see cref="Read"/> and <see cref="CompileAndRead"/> run: every PLC of the ticked groups is
    /// exported (a re-read takes over what matches the earlier reading), the candidates are found and the window goes on.</summary>
    private void ReadAllNow()
    {
        var project = Project!;
        var dir = Path.Combine(_store.StateDir, "snapshots", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        var baseline = ReadEverything ? null : BaselineReuse.NewestSnapshot(_store.StateDir, project.ProjectPath, dir, MergeFolders.Root);
        var reading = _engine.ReadAll(project.ProjectPath, FamiliesToRead, dir, baseline, Path.Combine(_store.StateDir, "snapshots"), p =>
        {
            // The new dictionary replaces the old one; the old one is never changed, so the window thread can keep reading it.
            if (p.PlcIndex > 0) _readNames = new Dictionary<int, string>(_readNames) { [p.PlcIndex] = p.Plc };
            Reading = new SnapshotProgress { Plc = p.Plc, Done = p.Done, Total = p.Total, PlcIndex = p.PlcIndex, Plcs = p.Plcs };
            Touch();
        }, MergeFolders.Root);
        Reading = null;
        _snapshot = reading.Snapshot;
        _known = _snapshot.Plcs.GroupBy(p => p.Family, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        SnapshotDir = _snapshot.Dir;
        ProjectState = new ProjectState { ProjectPath = project.ProjectPath, IsModified = reading.IsModified, Plcs = _snapshot.Plcs };
        ReadAt = DateTime.Now;
        ReadingSummary = reading.Reused == 0
            || !DateTime.TryParse(reading.ReusedBaselineAt, null, System.Globalization.DateTimeStyles.RoundtripKind, out var taken)
                ? ""
                : reading.Reused + " of " + reading.Snapshot.Entries.Count + " objects were the same as in the reading of "
                  + taken.ToLocalTime().ToString("HH:mm") + " and were not exported again";
        // The state folder must not grow with every reading: the oldest readings that no plan needs go.
        foreach (var name in SnapshotPruning.Prune(_store.StateDir)) Log("removed an old reading: " + name);
        FindCandidates();
        AfterReading();
    }

    /// <summary>The PLCs that differ from the others of their group, as the last reading shows them.</summary>
    private void FindCandidates()
    {
        _planCache = null;
        Candidates = _snapshot!.Plcs.Select(p => p.Family).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(f => SourceCandidates.Find(FamilyOf(f), _snapshot)).ToList();
    }

    /// <summary>
    /// Where the window goes after a reading. Setting a project up has two steps: while the second one (the objects
    /// that hold each PLC's own values) is still to do, the settings screen comes back after a reading. Else the
    /// window asks which PLC has the change.
    /// </summary>
    private void AfterReading()
    {
        Overview = null;
        Notice = "";
        if (Project != null && _settings.OwnValuesStepOf.Length > 0 && Same(_settings.OwnValuesStepOf, Project.ProjectName))
        {
            ShowOwnValues();
            return;
        }
        if (_snapshot!.Plcs.Count == 0)
        {
            Notice = "This project has no PLC software. There is nothing to copy.";
            State = WindowState.Start;
        }
        else if (Candidates.Count == 0)
        {
            Notice = "All PLCs are the same. There is nothing to copy. Compile and save your change in TIA Portal, then click Read the PLCs again.";
            State = WindowState.Start;
        }
        else
        {
            // The PLC with the newest change is chosen, unless its objects cannot all be read: then no other PLC is
            // chosen in its place (it has an older change), and the window says what to do.
            var newest = Candidates[0];
            if (newest.CannotBeSource)
            {
                Source = null;
                Notice = PickRefusal(newest)!;
            }
            else
            {
                Source = newest;
            }
            State = WindowState.Pick;
        }
    }

    private FamilyConfig FamilyOf(string name) =>
        Config.GetFamily(name) ?? new FamilyConfig { Name = name, PlcNamePattern = ".*" };

    /// <summary>Asks TIA Portal whether the project is saved now. One short connection, only because he clicked.</summary>
    public void CheckSaved()
    {
        if (IsBusy) return;
        var project = Project;
        if (project == null || !project.HasProject) return;
        Run("Checking whether the project is saved ...", () =>
        {
            var modified = _engine.HasUnsavedChanges(project.ProjectPath);
            ProjectState = new ProjectState
            {
                ProjectPath = project.ProjectPath, IsModified = modified, Plcs = ProjectState?.Plcs ?? Array.Empty<PlcInfo>()
            };
        });
    }

    /// <summary>
    /// Runs an action as the engine's work: the window is busy while it runs, and a failure becomes the window's
    /// error instead of ending the worker. Only for jobs that write nothing.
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

    /// <summary>The sentence of a failure, without the type names of the program.</summary>
    internal static string Because(Exception ex) =>
        ex is WindowException || ex is WindowRefusedException ? ex.Message : "Something unexpected went wrong: " + ex.Message;
}
