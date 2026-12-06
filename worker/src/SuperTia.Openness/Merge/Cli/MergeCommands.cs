using SuperTia.Merge;
using SuperTia.Merge.Config;
using SuperTia.Merge.Planning;
using SuperTia.Merge.Service;

namespace SuperTia.Openness.Merge;

/// <summary>
/// One command of TiaMerge's command line, run inside the worker (TiaMergeApplication without the console):
/// the same option checks, the same exit codes (0 to 4), the same refusals. What the command printed comes
/// back as lines.
/// </summary>
internal static class MergeCommands
{
    /// <summary>Runs a command. commandLine is parsed from the action's arguments; the exit code is in Code.</summary>
    public static CommandResult Run(string command, CommandLine commandLine, TiaMergeConfig? config, string? stateDir)
    {
        var name = command.ToLowerInvariant();
        using var context = RunContext.Open(config, stateDir, name.Length > 0 ? name : "merge");
        var code = ExitCodes.Success;
        try
        {
            code = name switch
            {
                "list" => new ListCommand().Run(commandLine, context),
                "init" => new InitCommand().Run(commandLine, context),
                "snapshot" => new SnapshotCommand().Run(commandLine, context),
                "diff" => new DiffCommand().Run(commandLine, context),
                "plan" => new PlanCommand().Run(commandLine, context),
                "sync" => new SyncCommand().Run(commandLine, context),
                "rollback" => new RollbackCommand().Run(commandLine, context),
                _ => Usage(context, "Unknown command '" + command + "'.")
            };
            return Result(code, context);
        }
        catch (UsageException ex) { code = ExitCodes.Usage; return Result(Usage(context, ex.Message), context); }
        catch (ConfigException ex) { code = ExitCodes.Usage; return Result(Usage(context, ex.Message), context); }
        catch (TiaSessionException ex) { code = ExitCodes.Usage; return Result(Usage(context, ex.Message), context); }
        // A refused plan: nothing was written. Every line says why.
        catch (PlanRejectedException ex)
        {
            code = ExitCodes.PlanProblem;
            foreach (var line in ex.Lines) context.Log(line);
            return Result(code, context, refused: true);
        }
        catch (SnapshotException ex) { code = ExitCodes.Failed; return Result(Failure(context, ex.Message), context); }
        catch (Exception ex) { code = ExitCodes.Failed; return Result(Failure(context, "Unexpected error: " + Describe(ex)), context); }
        finally
        {
            context.Trace("exit code " + code);
        }
    }

    private static CommandResult Result(int code, RunContext context, bool refused = false)
    {
        var planFile = context.Output.FirstOrDefault(l => l.StartsWith("Plan file: ", StringComparison.Ordinal))?.Substring("Plan file: ".Length) ?? "";
        return new CommandResult(code, refused || code == ExitCodes.PlanProblem, context.Output.ToList(), context.Messages.ToList(),
            context.LogFilePath, context.StateDir, context.Config?.ConfigFilePath ?? "", planFile);
    }

    private static int Usage(RunContext context, string message)
    {
        context.Log("error: " + message);
        return ExitCodes.Usage;
    }

    private static int Failure(RunContext context, string message)
    {
        // A message with several lines (for example everything that is stale in a plan) keeps the "error:" only on the first.
        context.Log("error: " + message.Replace(Environment.NewLine, Environment.NewLine + "        "));
        return ExitCodes.Failed;
    }

    private static string Describe(Exception exception)
    {
        var parts = new List<string>();
        for (var e = exception; e != null && !parts.Contains(e.Message); e = e.InnerException!) parts.Add(e.Message);
        return string.Join(" <- ", parts);
    }
}

/// <summary>What a command came out with: the exit code, what it printed, and where its files are.</summary>
internal sealed class CommandResult
{
    public CommandResult(int code, bool refused, IReadOnlyList<string> output, IReadOnlyList<string> messages, string logFile, string stateDir,
        string settingsFile, string planFile)
    {
        Code = code;
        Refused = refused;
        Output = output;
        Messages = messages;
        LogFile = logFile;
        StateDir = stateDir;
        SettingsFile = settingsFile;
        PlanFile = planFile;
    }

    /// <summary>0 done; 1 differences found (diff); 2 plan refused; 3 command failed; 4 wrong usage or configuration.</summary>
    public int Code { get; }

    /// <summary>True when the engine refused before it wrote anything (exit code 2).</summary>
    public bool Refused { get; }

    /// <summary>The regular output of the command, line by line.</summary>
    public IReadOnlyList<string> Output { get; }

    /// <summary>What the command reported while it ran and what went wrong.</summary>
    public IReadOnlyList<string> Messages { get; }

    public string LogFile { get; }

    public string StateDir { get; }

    public string SettingsFile { get; }

    /// <summary>The plan file a plan command wrote, when it wrote one.</summary>
    public string PlanFile { get; }

    public Dictionary<string, object?> Model() => MergeJson.Model(
        ("code", Code), ("refused", Refused), ("output", Output), ("messages", Messages), ("logFile", LogFile),
        ("stateDir", StateDir), ("settingsFile", SettingsFile.Length > 0 ? SettingsFile : null), ("planFile", PlanFile.Length > 0 ? PlanFile : null));
}
