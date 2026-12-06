using System.Text;
using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Service;

namespace SuperTia.Openness.Merge;

internal static class ExitCodes
{
    public const int Success = 0;

    /// <summary>diff: at least one object really differs.</summary>
    public const int DifferencesFound = 1;

    /// <summary>plan: blocking problems or stale (phase 2).</summary>
    public const int PlanProblem = 2;

    /// <summary>A command failed, for example because the connection to TIA Portal was lost.</summary>
    public const int Failed = 3;

    /// <summary>Wrong usage or configuration.</summary>
    public const int Usage = 4;
}

/// <summary>
/// One command run of TiaMerge's command line, inside the worker: the configuration (when the command needs
/// one), the state folder, a log file, and what the command prints. TiaMerge wrote to the console; here the
/// regular output and the messages go to two lists that the action returns as JSON. Super Tia has no working
/// directory: the settings path and the state folder are given (one folder per project, MergeFolders).
/// </summary>
internal sealed class RunContext : IDisposable
{
    private readonly StreamWriter? _writer;

    private RunContext(TiaMergeConfig? config, string stateDir, string logPath)
    {
        Config = config;
        StateDir = stateDir;
        Directory.CreateDirectory(Path.GetDirectoryName(logPath)!);
        _writer = new StreamWriter(logPath, false, new UTF8Encoding(false)) { AutoFlush = true };
        LogFilePath = logPath;
    }

    public TiaMergeConfig? Config { get; }

    /// <summary>The state folder (TiaMerge's state\): snapshots, plans, backups, reports, logs.</summary>
    public string StateDir { get; }

    public string LogFilePath { get; }

    /// <summary>What the command prints as its result, line by line (the console's standard output).</summary>
    public List<string> Output { get; } = new();

    /// <summary>What the command reports while it runs and what went wrong (the console's error output).</summary>
    public List<string> Messages { get; } = new();

    /// <summary>Writes a line of regular output.</summary>
    public void Print(string line)
    {
        Output.Add(line);
        MergeJobRegistry.Say(line);
    }

    /// <summary>An empty line of regular output.</summary>
    public void Print() => Print("");

    /// <summary>Writes only to the log file.</summary>
    public void Trace(string message) => _writer?.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + message);

    /// <summary>A message for the user that is not regular output: the log file, the messages, and the job's lines.</summary>
    public void Log(string message)
    {
        _writer?.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + message);
        Messages.Add(message);
        MergeJobRegistry.Say(message);
    }

    /// <summary>
    /// Opens the log file for a run, under the state folder's logs. Without a state folder (init before any
    /// project has settings) under %LOCALAPPDATA%\SuperTia\rollout\logs.
    /// </summary>
    public static RunContext Open(TiaMergeConfig? config, string? stateDir, string command)
    {
        var dir = stateDir ?? (config != null && config.ConfigFilePath.Length > 0 ? config.ResolveStateDir() : MergeFolders.Root);
        var logDir = Path.Combine(dir, "logs");
        Directory.CreateDirectory(logDir);
        var logPath = Path.Combine(logDir, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") + "-" + command + ".log");
        var context = new RunContext(config, dir, logPath);
        context.Trace("run: " + Tool.Name + " " + Tool.Version + " " + command);
        return context;
    }

    public void Dispose() => _writer?.Dispose();
}
