using System.Text.Json;
using SuperTia.McpServer.Worker;
using SuperTia.Merge.Service;

namespace SuperTia.McpServer.Tools;

/// <summary>
/// What the merge_* tools share: one call into the roll-out engine (worker method "merge"), and the polling of
/// the job a long action returns. Nothing is ever saved in TIA Portal and nothing is downloaded by the engine;
/// every tool description says so.
/// </summary>
internal static class MergeToolSupport
{
    public const string SafetyNote = "The roll-out engine never saves the project in TIA Portal and never downloads to a PLC. The project must be saved in TIA Portal before a copy: close it without saving to undo everything.";

    /// <summary>The arguments of an action as the worker takes them: any object (a dictionary with JSON values).</summary>
    public static string ArgsJson(object? arguments) => arguments == null ? "{}" : JsonSerializer.Serialize(arguments);

    /// <summary>
    /// Runs an action. With waitSeconds above zero, a job the action returns is polled (job.status) until it
    /// ends or the time is up; the answer is then the job's status with its lines and result. Zero returns the
    /// job descriptor at once.
    /// </summary>
    public static async Task<string> RunAsync(OpennessWorkerClient workerClient, string action, object? arguments, int? tiaVersion, int waitSeconds)
    {
        var reply = await workerClient.MergeAsync(action, ArgsJson(arguments), tiaVersion).ConfigureAwait(false);
        if (waitSeconds <= 0 || reply.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return reply;
        var id = JobId(reply);
        if (id == null) return reply;
        var cursor = Cursor(reply);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        string last = reply;
        while (clock.Elapsed.TotalSeconds < waitSeconds)
        {
            await Task.Delay(1500).ConfigureAwait(false);
            var status = await workerClient.MergeAsync("job.status", ArgsJson(new Dictionary<string, object> { ["id"] = id, ["after"] = cursor }), tiaVersion).ConfigureAwait(false);
            if (status.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return last + "\n" + status;
            last = status;
            cursor = Cursor(status);
            if (State(status) != "running") return status;
        }
        return last;
    }

    private static string? JobId(string reply)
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

    private static string State(string reply)
    {
        try
        {
            using var doc = JsonDocument.Parse(reply);
            return doc.RootElement.TryGetProperty("state", out var state) ? state.GetString() ?? "" : "";
        }
        catch (JsonException) { return ""; }
    }

    /// <summary>
    /// True when the engine's screen is that of a window that was not opened yet: the start screen, no project open
    /// and no project found by a search. TiaMerge's window searched for the project when it opened; a first call plays
    /// that part (see merge_status), so it never says "No project is open" while TIA Portal has one.
    /// </summary>
    public static bool KnowsNoProject(string screenJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(screenJson);
            var root = doc.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.String && state.GetString() == "Start"
                && root.TryGetProperty("projectOpen", out var open) && open.ValueKind == JsonValueKind.False
                && (!root.TryGetProperty("projects", out var projects) || (projects.ValueKind == JsonValueKind.Array && projects.GetArrayLength() == 0));
        }
        catch (JsonException) { return false; }
    }

    /// <summary>A list argument of a tool as the command line takes it: comma-separated, without empty parts; null for none.</summary>
    public static string? Split(string? list) => string.IsNullOrWhiteSpace(list)
        ? null
        : string.Join(",", list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>The action names of a prefix, for the tool descriptions.</summary>
    public static string Names(string prefix) => string.Join(", ", MergeActions.All.Where(a => a.Prefix == prefix).Select(a => a.Name.Substring(prefix.Length + 1)));

    public const string WriteActions = "merge_sync, merge_rollback, merge_copy, merge_undo, merge_hmi_copy, merge_hmi_undo, merge_job_stop";

    public static bool IsWrite(string action)
    {
        var info = MergeActions.Find(action);
        return info == null || info.Writes || info.Name == "job.stop";
    }
}
