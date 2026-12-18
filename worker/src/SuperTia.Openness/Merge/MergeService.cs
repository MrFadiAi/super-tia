using System.Text;
using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Hmi;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Service;
using SuperTia.Merge.Window;

namespace SuperTia.Openness.Merge;

/// <summary>
/// The state of the roll-out engine in this worker process: the flow of the window for PLCs, the flow of the
/// window for HMI tags, the engines behind them, the jobs and the engine thread. TiaMerge had a working
/// directory with tiamerge.json and state\; here the state lives per project under MergeFolders.Root, and the
/// flow takes the settings of the project that is open (WindowFlow.FindSettingsFile) exactly as the window did.
/// One process handles one request at a time; everything that touches TIA Portal runs on the engine thread.
/// </summary>
public sealed class MergeService
{
    private static MergeService? _current;

    private readonly MergeJobRegistry _jobs = new();
    private readonly MergeEngineThread _engine = new("SuperTia roll-out engine");
    private readonly MergeEngineRecorder _windowRefusals;
    private readonly MergeEngineRecorder _hmiRefusals;
    private readonly MergeRouter _router;
    private readonly WindowFlow _window;
    private readonly HmiFlow _hmi;
    /// <summary>The handlers of the HMI window by action (they need the settings in use, synced before every call).</summary>
    private readonly Dictionary<string, MergeHandler> _hmiHandlers = new(StringComparer.OrdinalIgnoreCase);
    private WindowLog? _log;
    private string _logStateDir = "";

    private MergeService()
    {
        // Before a project is known the flow works with no settings and a state folder of its own; the settings of
        // the open project are taken by Search (TakeSettingsOf), and a project set up here gets a folder of its own.
        // The last remembered project seeds the first search: connect once — a restarted worker reconnects by itself.
        var config = new TiaMergeConfig { ProjectPath = MergeFolders.LastProject() };
        _windowRefusals = new MergeEngineRecorder(new TiaEngine(config.Sync, Log));
        _hmiRefusals = new MergeEngineRecorder(new TiaHmiEngine(Log));
        _window = new WindowFlow(_windowRefusals, config, MergeFolders.BootstrapStateDir, () => new PlanStore(StateDir()).NewPlanId(), Log)
        {
            FindSettingsFile = MergeFolders.SettingsFileOfProject,
            FoldersForProject = MergeFolders.FoldersFor,
            SettingsFolder = MergeFolders.Root,
            // Whether TIA Portal's allow list has exactly the program that runs (the stable starter): decides the wait hint.
            TrustedByPortal = OpennessApproval.IsApproved(OpennessApproval.ProgramFile())
        };
        _hmi = new HmiFlow(_hmiRefusals, config, MergeFolders.BootstrapStateDir, () => new HmiPlanStore(StateDir()).NewPlanId(), Log)
        {
            TrustedByPortal = _window.TrustedByPortal,
            FindSettingsFile = MergeFolders.SettingsFileOfProject,
            FoldersForProject = MergeFolders.FoldersFor,
        };
        _router = new MergeRouter(_jobs, _engine, () => _window.Project?.ProjectPath);
        WindowActions.Register(_router, () => _window, () => StateDir(), _windowRefusals);
        RegisterHmi(_router);
        RegisterCommands(_router);
    }

    /// <summary>The service of this worker process; made at the first request.</summary>
    public static MergeService Current => _current ??= new MergeService();

    public MergeRouter Router => _router;

    /// <summary>True while a roll-out job of this worker process runs on the engine thread and may touch TIA Portal.</summary>
    public static bool JobRunning => _current?._router.IsJobRunning ?? false;

    /// <summary>
    /// The log line of the engine: the job's lines (job.status gives them), and the window log of the project in
    /// use (state\logs\window-&lt;time&gt;.log, as TiaMerge's window wrote it).
    /// </summary>
    private void Log(string line)
    {
        _jobs.Line(line);
        try
        {
            var dir = StateDir();
            if (_log == null || !string.Equals(dir, _logStateDir, StringComparison.OrdinalIgnoreCase))
            {
                _log?.Dispose();
                _logStateDir = dir;
                _log = new WindowLog(dir);
            }
            _log.Write(line);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { /* The log is not part of what the engine does. */ }
    }

    /// <summary>The state folder in use: the one of the settings (TiaMerge's state\), or the bootstrap folder without settings.</summary>
    private string StateDir()
    {
        var config = _window.Config;
        return config.ConfigFilePath.Length > 0 ? config.ResolveStateDir() : MergeFolders.BootstrapStateDir;
    }

    private string HmiStateDir() => _hmi.Config.ConfigFilePath.Length > 0 ? _hmi.Config.ResolveStateDir() : MergeFolders.BootstrapStateDir;

    /// <summary>
    /// The HMI window goes with the settings in use now: when the PLC window took another settings file since
    /// (chosen, found for the open project, or made by setting a project up), the HMI flow takes it too; and it
    /// starts on the project the PLC window found.
    /// </summary>
    private void SyncHmi()
    {
        var settings = _window.Config;
        if (!string.Equals(settings.ConfigFilePath, _hmi.Config.ConfigFilePath, StringComparison.OrdinalIgnoreCase)
            || !PathUtil.SamePath(settings.ProjectPath, _hmi.Config.ProjectPath))
            _hmi.UseSettings(settings);
        if (_hmi.Project == null && _window.Project != null) _hmi.SelectProject(_window.Project);
    }

    /// <summary>The handlers of the HMI window, with the settings in use synced before every call.</summary>
    private void RegisterHmi(MergeRouter router)
    {
        HmiActions.Register((action, handler) => _hmiHandlers[action] = handler, () => _hmi, () => HmiStateDir(), _hmiRefusals);
        foreach (var action in MergeActions.All.Where(a => a.Prefix == "hmi").Select(a => a.Name))
        {
            router.Register(action, (a, j) =>
            {
                SyncHmi();
                return _hmiHandlers[action](a, j);
            });
        }
        // The live screen while an HMI job runs (the router answers hmi.status with it at once, without
        // queueing behind the job — see MergeRouter.Dispatch). Without SyncHmi: it must run on the engine
        // thread, and the snapshot reads only the members the job replaces.
        router.RegisterStatusScreen("hmi.status", () => HmiScreens.Progress(_hmi));
    }

    // ---- the commands of the command line -----------------------------------------------------------------------------

    /// <summary>camelCase argument → the option of TiaMerge's command line. projectPath selects the project; config is not given.</summary>
    private static readonly (string Argument, string Option, bool Flag)[] Options =
    {
        ("family", "family", false), ("plc", "plc", false), ("full", "full", true), ("source", "source", false), ("targets", "targets", false),
        ("only", "only", false), ("snapshot", "snapshot", false), ("out", "out", false), ("skipSame", "skip-same", true),
        ("planFile", "plan", false), ("yes", "yes", true), ("acceptOverwriteWarnings", "accept-overwrite-warnings", true),
        ("allowUnsaved", "allow-unsaved", true), ("noCompile", "no-compile", true), ("allowChangedSource", "allow-changed-source", true),
        ("all", "all", true), ("force", "force", true), ("protect", "protect", false), ("project", "project", false)
    };

    private void RegisterCommands(MergeRouter router)
    {
        foreach (var name in new[] { "cli.list", "cli.init", "cli.snapshot", "cli.diff", "cli.plan", "cli.sync", "cli.rollback" })
        {
            var command = name.Substring(4);
            router.Register(name, (a, j) => Command(command, a, j!));
        }
    }

    /// <summary>
    /// A command of TiaMerge's command line: the arguments become its options (the same parser, the same
    /// refusals), and the result is what it printed with its exit code. Codes 3 and 4 end the job as failed.
    /// </summary>
    private Dictionary<string, object?> Command(string command, MergeArgs a, MergeJob job)
    {
        // Unknown arguments are refused as unknown options are (exit 4): nothing is read before that.
        var unknown = a.Names.Where(n => n != "projectPath" && !Options.Any(o => string.Equals(o.Argument, n, StringComparison.OrdinalIgnoreCase))).ToList();
        if (unknown.Count > 0)
            throw new MergeJobFailedException("Unknown argument" + (unknown.Count > 1 ? "s" : "") + " " + string.Join(", ", unknown) + " for " + command + ".",
                MergeJson.Model(("code", ExitCodes.Usage), ("refused", false), ("command", command), ("error", "Unknown argument" + (unknown.Count > 1 ? "s" : "") + " " + string.Join(", ", unknown) + " for " + command + ".")));
        var words = new List<string> { command };
        foreach (var (argument, option, flag) in Options)
        {
            if (!a.Has(argument)) continue;
            if (flag)
            {
                if (a.Bool(argument)) words.Add("--" + option);
            }
            else
            {
                var values = a.Strings(argument);
                if (values.Count > 0) words.Add("--" + option + "=" + string.Join(",", values));
            }
        }
        var commandLine = CommandLine.Parse(words);
        var config = SettingsFor(command, a.String("projectPath"), out var stateDir);
        job.Progress = () => MergeJson.Model(("busy", "Running " + command + " ..."));
        var result = MergeCommands.Run(command, commandLine, config, stateDir);
        if (result.Code == ExitCodes.Failed || result.Code == ExitCodes.Usage)
            throw new MergeJobFailedException(string.Join("\n", result.Messages.Where(m => m.StartsWith("error:", StringComparison.Ordinal))
                .DefaultIfEmpty(string.Join("\n", result.Messages.Take(3)))), result.Model());
        return result.Model();
    }

    /// <summary>
    /// The settings a command works with: the project named with projectPath, else the project whose settings are
    /// in use (the window's), else the one project TIA Portal has open (nothing is connected for that). Null for
    /// a command that needs none (list, init) when there are none; a UsageException when a needed file cannot be used.
    /// </summary>
    private TiaMergeConfig? SettingsFor(string command, string? project, out string? stateDir)
    {
        stateDir = null;
        var optional = command == "list" || command == "init";
        string? file;
        if (project != null)
        {
            file = MergeFolders.SettingsFile(project);
            if (!File.Exists(file))
            {
                if (optional) return null;
                throw new UsageException("No settings found for project " + project + ". Set the project up (win.open_settings), or run cli.init first.");
            }
        }
        else if (_window.Config.ConfigFilePath.Length > 0)
        {
            file = _window.Config.ConfigFilePath;
        }
        else
        {
            // The one project TIA Portal has open, as tiamerge.json named one; nothing is connected.
            var open = OpenProjectFinder.Find().Where(p => p.HasProject).ToList();
            if (open.Count == 1 && File.Exists(MergeFolders.SettingsFile(open[0].ProjectPath))) file = MergeFolders.SettingsFile(open[0].ProjectPath);
            else if (optional) return null;
            else throw new UsageException("No settings found. Pass projectPath, set the project up (win.open_settings), or run cli.init first."
                + (open.Count == 0 ? "" : " Open projects: " + string.Join(", ", open.Select(p => p.ProjectPath)) + "."));
        }
        var config = TiaMergeConfig.Load(file);
        stateDir = config.ResolveStateDir();
        return config;
    }

    /// <summary>Writes the window log: state\logs\window-&lt;time&gt;.log, every line the engine reports.</summary>
    private sealed class WindowLog : IDisposable
    {
        private readonly StreamWriter _writer;
        private readonly object _gate = new();

        public WindowLog(string stateDir)
        {
            var folder = Path.Combine(stateDir, "logs");
            Directory.CreateDirectory(folder);
            FilePath = Path.Combine(folder, "window-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + ".log");
            _writer = new StreamWriter(FilePath, false, new UTF8Encoding(false)) { AutoFlush = true };
        }

        public string FilePath { get; }

        public void Write(string line)
        {
            lock (_gate)
            {
                try { _writer.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + line); }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
        }

        public void Dispose()
        {
            lock (_gate) _writer.Dispose();
        }
    }
}
