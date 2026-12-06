using System.Globalization;
using System.Text.Json;
using SuperTia.Merge.Service;

namespace SuperTia.McpServer.Merge;

/// <summary>One call into the roll-out engine of the worker (worker method <c>merge</c>).</summary>
public interface IMergeCall
{
    Task<string> CallAsync(string action, string argsJson, int? tiaVersion);
}

/// <summary>
/// <c>supertia merge ...</c>: TiaMerge's command line inside Super Tia. The commands are the same, with the same
/// options and the same exit codes, and run in the worker of the TIA version that has the project open:
/// <c>list</c>, <c>init</c>, <c>snapshot</c>, <c>diff</c>, <c>plan</c>, <c>sync</c>, <c>rollback</c>. What they print
/// comes line by line while the command runs. <c>action</c> reaches every action of the engine (win.*, hmi.*, cli.*)
/// and prints its JSON.
/// </summary>
internal static class MergeCommandLine
{
    public const string Help =
        """
        supertia merge <command> [options]      TiaMerge's commands, run by Super Tia's worker
          list          The open project and every PLC with its group
          init          Write the settings of the project: --family "<name>=<pattern>" [--protect "<family>:<object>"] [--force]
          snapshot      Read every PLC of the groups: [--family <group>] [--plc <PLC>] [--full] [--out <folder>]
          diff          Compare PLCs: [--source <PLC>] [--targets <a,b|all>] [--family <group>] [--snapshot <folder>] [--out <file>]
          plan          Write the plan file: --source <PLC> [--targets <a,b|all>] [--only <globs>] [--family <group>]
                              [--snapshot <folder>] [--out <file>] [--skip-same]
          sync          Carry out a plan file: --plan <file> --yes [--accept-overwrite-warnings] [--allow-unsaved] [--no-compile]
                              [--accept-identity-risk]
          rollback      Put PLCs back from the backups of a sync: --plan <id or file> [--plc <a,b> | --all] --yes [--force]
        For every command: --project <path of the open project>  --tia-version <16|18|21>  (else: the version with a project open)
        supertia merge action <name> [--<argument> <value> ...]   Any action of the engine (win.*, hmi.*, cli.*, job.*), as JSON;
                              --project, --tia-version and --wait count here too
        Exit codes: 0 done; 1 differences found (diff); 2 plan refused; 3 failed; 4 wrong usage
        """;

    private static readonly string[] Commands = ["list", "init", "snapshot", "diff", "plan", "sync", "rollback"];

    /// <summary>The option of TiaMerge's command line and the argument of the action it becomes.</summary>
    private static readonly Dictionary<string, string> Options = new(StringComparer.OrdinalIgnoreCase)
    {
        ["family"] = "family", ["plc"] = "plc", ["full"] = "full", ["source"] = "source", ["targets"] = "targets",
        ["only"] = "only", ["snapshot"] = "snapshot", ["out"] = "out", ["skip-same"] = "skipSame", ["plan"] = "planFile",
        ["yes"] = "yes", ["accept-overwrite-warnings"] = "acceptOverwriteWarnings", ["allow-unsaved"] = "allowUnsaved",
        ["no-compile"] = "noCompile", ["allow-changed-source"] = "allowChangedSource", ["all"] = "all", ["force"] = "force",
        ["protect"] = "protect", ["accept-identity-risk"] = "acceptIdentityRisk",
    };

    private static readonly string[] Global = ["project", "tia-version", "wait"];

    /// <summary>The options each command knows, as TiaMerge's command line does (the command itself checks them again).</summary>
    private static readonly Dictionary<string, string[]> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["list"] = [],
        ["init"] = ["family", "protect", "force"],
        ["snapshot"] = ["family", "plc", "full", "out"],
        ["diff"] = ["snapshot", "source", "family", "targets", "out"],
        ["plan"] = ["snapshot", "source", "family", "targets", "only", "out", "skip-same"],
        ["sync"] = ["plan", "yes", "accept-overwrite-warnings", "allow-unsaved", "no-compile", "allow-changed-source", "accept-identity-risk"],
        ["rollback"] = ["plan", "plc", "all", "yes", "force"],
    };

    /// <summary>The options that are switches (a value is not read from the next word).</summary>
    private static readonly string[] Switches = ["full", "yes", "skip-same", "accept-overwrite-warnings", "allow-unsaved", "no-compile", "allow-changed-source", "all", "force", "accept-identity-risk"];

    /// <summary>What the command line asks: one action with its arguments, and how and where it runs.</summary>
    public sealed record Request(
        string Action,
        IReadOnlyDictionary<string, object?> Arguments,
        string? ProjectPath,
        int? TiaVersion,
        int? WaitSeconds,
        IReadOnlyList<string> Problems)
    {
        public static Request Problem(params string[] lines) => new("", new Dictionary<string, object?>(), null, null, null, lines);
    }

    /// <summary>Reads the words after <c>merge</c>. Problems say what is wrong with them (exit code 4).</summary>
    public static Request Parse(string[] words)
    {
        if (words.Length == 0 || words[0] is "--help" or "-h" or "help") return Request.Problem("");
        var action = words[0] is "action" && words.Length > 1 ? words[1] : "cli." + words[0];
        var known = words[0] == "action"
            ? MergeActions.Find(action) != null
            : Commands.Contains(words[0], StringComparer.OrdinalIgnoreCase);
        if (!known)
        {
            return Request.Problem("Unknown merge command '" + words[0] + "'.",
                words[0] == "action" ? "Known actions: " + string.Join(", ", MergeActions.Names) : "Known commands: " + string.Join(", ", Commands) + ".");
        }

        var arguments = new Dictionary<string, object?>();
        string? project = null;
        int? version = null;
        int? wait = null;
        var problems = new List<string>();
        var rest = words.Skip(words[0] == "action" ? 2 : 1).ToList();
        for (var i = 0; i < rest.Count; i++)
        {
            var word = rest[i];
            if (!word.StartsWith("--", StringComparison.Ordinal))
            {
                problems.Add("Unexpected word '" + word + "': options start with --.");
                continue;
            }

            var equal = word.IndexOf('=');
            var name = (equal > 2 ? word.Substring(2, equal - 2) : word.Substring(2)).ToLowerInvariant();
            string? value = equal > 2 ? word.Substring(equal + 1) : null;
            var flagOnly = words[0] != "action" && Switches.Contains(name, StringComparer.OrdinalIgnoreCase);
            if (value == null && i + 1 < rest.Count && !rest[i + 1].StartsWith("--", StringComparison.Ordinal) && !flagOnly)
            {
                value = rest[++i];
            }

            switch (name)
            {
                case "help":
                case "h":
                    return Request.Problem("");
                case "project":
                    project = value;
                    break;
                case "tia-version":
                    // Super Tia is built for these three; each has a worker of its own.
                    if (value == null || !int.TryParse(value, out var major) || major is not (16 or 18 or 21))
                        problems.Add("--tia-version needs 16, 18 or 21.");
                    else
                        version = major;
                    break;
                case "wait":
                    if (value == null || !int.TryParse(value, out var seconds) || seconds < 0)
                        problems.Add("--wait needs a number of seconds.");
                    else
                        wait = seconds;
                    break;
                default:
                    if (words[0] != "action" && (!Options.TryGetValue(name, out var argument) || !Allowed[words[0].ToLowerInvariant()].Contains(name, StringComparer.OrdinalIgnoreCase)))
                    {
                        problems.Add("Unknown option --" + name + " for " + words[0] + ".");
                        break;
                    }

                    argument = words[0] == "action" ? name : Options[name];
                    var typed = value == null ? true : Value(value);
                    // A repeated option is a list: --family a --family b.
                    if (arguments.TryGetValue(argument, out var earlier))
                    {
                        var values = Expand(earlier as IEnumerable<object?> ?? [earlier]);
                        values.Add(typed);
                        arguments[argument] = values;
                    }
                    else
                    {
                        arguments[argument] = typed;
                    }

                    break;
            }
        }

        if (project != null) arguments["projectPath"] = project;
        return new Request(action, arguments, project, version, wait, problems);
    }

    private static List<object?> Expand(IEnumerable<object?> list)
    {
        var result = new List<object?>();
        foreach (var item in list) result.AddRange(item is IEnumerable<object?> inner ? inner : [item]);
        return result;
    }

    /// <summary>A word as the engine's JSON has it: true, false, a number or text.</summary>
    private static object Value(string word) => word.ToLowerInvariant() switch
    {
        "true" => true,
        "false" => false,
        _ => int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number) ? number : word,
    };

    /// <summary>
    /// Runs the request. The lines of a long action come as the engine reports them; the exit code is TiaMerge's
    /// (0 to 4). A copy, an undo, a sync or a rollback always runs to its end here: the job lives in this process's
    /// worker.
    /// </summary>
    public static async Task<int> Run(Request request, IMergeCall call, TextWriter output, TextWriter error)
    {
        if (request.Problems.Count > 0)
        {
            foreach (var problem in request.Problems.Where(p => p.Length > 0)) error.WriteLine("error: " + problem);
            if (request.Problems.Count == 1 && request.Problems[0].Length == 0)
            {
                output.WriteLine(Help);
                return 0;
            }

            error.WriteLine();
            error.WriteLine(Help);
            return 4;
        }

        var writes = MergeActions.Find(request.Action)?.Writes == true;
        var args = JsonSerializer.Serialize(request.Arguments);
        var reply = await call.CallAsync(request.Action, args, request.TiaVersion).ConfigureAwait(false);
        if (reply.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
        {
            error.WriteLine(reply);
            return 3;
        }

        var job = Job(reply);
        if (job == null)
        {
            output.WriteLine(Pretty(reply));
            return 0;
        }

        var cursor = Cursor(reply);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            await Task.Delay(700).ConfigureAwait(false);
            var status = await call.CallAsync("job.status", JsonSerializer.Serialize(new Dictionary<string, object> { ["id"] = job, ["after"] = cursor }), request.TiaVersion).ConfigureAwait(false);
            if (status.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
            {
                error.WriteLine(status);
                return 3;
            }

            var (lines, next) = Lines(status);
            cursor = next;
            foreach (var line in lines) output.WriteLine(line);
            output.Flush();
            var state = State(status);
            if (state == "running" && request.WaitSeconds is { } seconds && !writes && clock.Elapsed.TotalSeconds >= seconds)
            {
                error.WriteLine("Still running after " + seconds + " s (job " + job + "). Its result comes with: supertia merge action job.status --id " + job);
                return 0;
            }

            if (state != "running")
            {
                foreach (var line in JobLines(status)) error.WriteLine(line);
                return state == "failed" ? 3 : state == "stopped" ? 0 : Code(status);
            }
        }
    }

    /// <summary>The error and the lines of a refusal of a job that ended badly.</summary>
    private static IEnumerable<string> JobLines(string status)
    {
        using var doc = JsonDocument.Parse(status);
        if (doc.RootElement.TryGetProperty("error", out var message) && message.ValueKind == JsonValueKind.String) yield return "error: " + message.GetString();
        if (doc.RootElement.TryGetProperty("refusal", out var refusal) && refusal.ValueKind == JsonValueKind.Object
            && refusal.TryGetProperty("lines", out var lines) && lines.ValueKind == JsonValueKind.Array)
            foreach (var line in lines.EnumerateArray()) yield return line.GetString() ?? "";
    }

    /// <summary>The exit code of a command (TiaMerge's 0 to 4); 0 for the steps of the windows.</summary>
    private static int Code(string status)
    {
        using var doc = JsonDocument.Parse(status);
        return doc.RootElement.TryGetProperty("result", out var result) && result.ValueKind == JsonValueKind.Object
            && result.TryGetProperty("code", out var code) && code.TryGetInt32(out var value) ? value : 0;
    }

    private static string? Job(string reply)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply);
            return doc.RootElement.TryGetProperty("job", out var job) && job.TryGetProperty("id", out var id) ? id.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static int Cursor(string reply)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply);
            return doc.RootElement.TryGetProperty("cursor", out var cursor) && cursor.TryGetInt32(out var value) ? value : 0;
        }
        catch (JsonException) { return 0; }
    }

    private static (IReadOnlyList<string> Lines, int Cursor) Lines(string status)
    {
        try
        {
            using var doc = JsonDocument.Parse(status);
            var lines = doc.RootElement.TryGetProperty("lines", out var items) && items.ValueKind == JsonValueKind.Array
                ? items.EnumerateArray().Select(l => l.GetString() ?? "").ToList()
                : new List<string>();
            return (lines, doc.RootElement.TryGetProperty("cursor", out var cursor) && cursor.TryGetInt32(out var value) ? value : 0);
        }
        catch (JsonException) { return (new List<string>(), 0); }
    }

    private static string State(string status)
    {
        try
        {
            using var doc = JsonDocument.Parse(status);
            return doc.RootElement.TryGetProperty("state", out var state) ? state.GetString() ?? "" : "";
        }
        catch (JsonException) { return ""; }
    }

    private static string Pretty(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (JsonException) { return json; }
    }
}
