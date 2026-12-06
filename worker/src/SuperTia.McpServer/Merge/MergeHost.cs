using System.Text.Json;
using SuperTia.McpServer.Trust;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Merge;

/// <summary>
/// <c>SuperTia.McpServer merge ...</c>: finds the TIA Portal version that has the project open (each version has a
/// worker of its own) and hands the command to <see cref="MergeCommandLine"/>.
/// </summary>
internal static class MergeHost
{
    public static async Task<int> RunAsync(string[] words, OpennessWorkerClient client, TextWriter output, TextWriter error)
    {
        // A person reads this output: only what the command prints, not the worker's diagnostics.
        OpennessWorkerClient.Quiet = true;
        var request = MergeCommandLine.Parse(words);
        var call = new Caller(client);
        if (request.Action.Length == 0) return await MergeCommandLine.Run(request, call, output, error).ConfigureAwait(false);
        int? version = request.TiaVersion;
        if (version == null && request.Problems.Count == 0)
        {
            var found = await ResolveVersion(call, Installed(await client.GetTiaVersionAsync().ConfigureAwait(false), error), request.ProjectPath).ConfigureAwait(false);
            if (found.Version == null)
            {
                error.WriteLine(found.Problem);
                return 4;
            }

            version = found.Version;
        }

        return await MergeCommandLine.Run(request with { TiaVersion = version }, call, output, error).ConfigureAwait(false);
    }

    /// <summary>The TIA Portal versions this computer has, from the answer of the worker's get_tia_version.</summary>
    internal static IReadOnlyList<int> Installed(string versionJson, TextWriter error)
    {
        try
        {
            using var doc = JsonDocument.Parse(versionJson);
            return doc.RootElement.TryGetProperty("installedVersions", out var versions) && versions.ValueKind == JsonValueKind.Array
                ? versions.EnumerateArray().Where(v => v.TryGetProperty("majorVersion", out _)).Select(v => v.GetProperty("majorVersion").GetInt32()).ToList()
                : new List<int>();
        }
        catch (JsonException)
        {
            error.WriteLine(versionJson);
            return new List<int>();
        }
    }

    /// <summary>
    /// The version to run in: the one that has the given project open; without a project the only version that has a
    /// project open. Nothing is connected for that: the start screen of the window only looks at the TIA Portal processes.
    /// </summary>
    internal static async Task<(int? Version, string Problem)> ResolveVersion(IMergeCall call, IReadOnlyList<int> installed, string? projectPath)
    {
        var open = new List<(int Version, IReadOnlyList<string> Projects)>();
        var unread = new List<string>();
        foreach (var major in installed)
        {
            var reply = await call.CallAsync("win.search", "{}", major).ConfigureAwait(false);
            // A TIA Portal that does not trust Super Tia yet answers that at once (see TrustQuestion): its project was not looked at.
            if (TrustQuestion.IsRefusal(reply, major))
            {
                unread.Add("TIA Portal V" + major);
                continue;
            }

            var projects = OpenProjects(reply);
            if (projects.Count > 0) open.Add((major, projects));
        }

        var listing = string.Join("; ", open.SelectMany(o => o.Projects.Select(p => "V" + o.Version + " " + p)));
        if (open.Count == 0)
        {
            if (installed.Count > 0 && unread.Count == installed.Count) return (null, TrustQuestion.Text());
            return (null, "No TIA Portal has a project open. Open the project in TIA Portal first."
                + (unread.Count > 0 ? " " + string.Join(" and ", unread) + (unread.Count == 1 ? " was not read: it does" : " were not read: they do") + " not trust Super Tia yet." : "")
                + (installed.Count == 0 ? " (No TIA Portal was found on this computer.)" : ""));
        }

        if (projectPath != null)
        {
            var mine = open.Where(o => o.Projects.Any(p => Paths.AlmostSame(p, projectPath))).Select(o => (int?)o.Version).ToList();
            return mine.Count == 1 ? (mine[0], "") : (null, "The project " + projectPath + " is not open in TIA Portal. Open projects: " + listing + ".");
        }

        return open.Count == 1 ? (open[0].Version, "") : (null, "Several TIA Portal versions have a project open; pass --tia-version 16, 18 or 21, or --project. Open projects: " + listing + ".");
    }

    /// <summary>The projects TIA Portal has open, from the start screen of the window (win.search).</summary>
    internal static IReadOnlyList<string> OpenProjects(string reply)
    {
        if (reply.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)) return new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(reply);
            var paths = new List<string>();
            foreach (var name in new[] { "project", "projects", "projectChoices" })
            {
                if (!doc.RootElement.TryGetProperty(name, out var items)) continue;
                if (items.ValueKind == JsonValueKind.Object) Add(paths, items);
                else if (items.ValueKind == JsonValueKind.Array)
                    foreach (var item in items.EnumerateArray()) Add(paths, item);
            }

            return paths.DistinctBy(Paths.Key).ToList();
        }
        catch (JsonException)
        {
            return new List<string>();
        }

        static void Add(List<string> paths, JsonElement item)
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("projectPath", out var path) && path.ValueKind == JsonValueKind.String
                && path.GetString() is { Length: > 0 } project)
                paths.Add(project);
        }
    }

    private sealed class Caller(OpennessWorkerClient client) : IMergeCall
    {
        public Task<string> CallAsync(string action, string argsJson, int? tiaVersion) => client.MergeAsync(action, argsJson, tiaVersion);
    }
}

internal static class Paths
{
    /// <summary>True when both name the same file, as Windows sees it: letters and slashes do not matter.</summary>
    public static bool AlmostSame(string a, string b) => string.Equals(Key(a), Key(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>The full path in capitals, without a trailing separator.</summary>
    public static string Key(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\', '/').ToUpperInvariant(); }
        catch (Exception ex) when (ex is ArgumentException || ex is PathTooLongException || ex is NotSupportedException) { return path; }
    }
}
