using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SuperTia.Merge.Config;
using SuperTia.Merge.Model;

namespace SuperTia.Merge.Service;

/// <summary>
/// Where Super Tia keeps everything of one TIA project for the roll-out engine. TiaMerge looked for tiamerge.json
/// in the current folder and kept `state\` next to it; Super Tia has no working directory, so every project has
/// a folder of its own under %LOCALAPPDATA%\SuperTia\rollout\&lt;key&gt;\ with settings.json (the content of
/// tiamerge.json) and the state folder the settings name ("state"): snapshots, plans, backups, reports, logs,
/// write.lock, window-settings.json, hmi-readings and hmi-plans, exactly as TiaMerge writes them.
/// </summary>
public static class MergeFolders
{
    /// <summary>The folder that holds a folder per project: the local application data folder, then "SuperTia" and "rollout"
    /// (%LOCALAPPDATA%\SuperTia\rollout). A test puts its own here.</summary>
    public static string Root { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SuperTia", "rollout");

    public const string SettingsFileName = "settings.json";

    /// <summary>
    /// The state folder the window uses before any project is known (no settings yet): under the root, never
    /// inside a project's folder. Nothing of a project is written here.
    /// </summary>
    public static string BootstrapStateDir => Path.Combine(Root, "_no-project");

    /// <summary>The state folder a new settings file names, relative to the settings file.</summary>
    public const string StateDirName = "state";

    /// <summary>
    /// The key of a project: its file name without extension, "-", and the first 8 lower-case hex characters of
    /// the SHA-256 of its full path (as TIA Portal reports it; Windows paths count regardless of letter case).
    /// Two projects with the same file name in other folders (a dated copy) get other keys, so their readings,
    /// plans and backups never mix.
    /// </summary>
    public static string Key(string? projectPath)
    {
        var full = Full(projectPath);
        var name = Path.GetFileNameWithoutExtension(full);
        var invalid = Path.GetInvalidFileNameChars();
        var text = new string((name ?? "").Select(c => c != '_' && invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        if (text.Length == 0) text = "project";
        return text + "-" + Hash(full);
    }

    /// <summary>The folder of a project: Root\&lt;key&gt;.</summary>
    public static string ProjectFolder(string? projectPath) => Path.Combine(Root, Key(projectPath));

    /// <summary>Root\&lt;key&gt;\settings.json.</summary>
    public static string SettingsFile(string? projectPath) => Path.Combine(ProjectFolder(projectPath), SettingsFileName);

    /// <summary>Root\last-project.json: the project the last search found, so a restarted worker reconnects to it.</summary>
    private static string LastProjectFile => Path.Combine(Root, "last-project.json");

    private sealed class LastProjectPayload
    {
        public LastProjectPayload(string projectPath) => ProjectPath = projectPath;
        public string ProjectPath { get; set; } = "";
    }

    /// <summary>
    /// The project path of the last selection, so a restart of the worker seeds its first search with it and the
    /// project comes back by itself (connect once). Empty when none is remembered or the file cannot be read.
    /// </summary>
    public static string LastProject()
    {
        try
        {
            var payload = JsonSerializer.Deserialize<LastProjectPayload>(File.ReadAllText(LastProjectFile));
            return payload?.ProjectPath ?? "";
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is JsonException) { return ""; }
    }

    /// <summary>Remembers a project selection for the next start; a null or empty path keeps what is remembered.</summary>
    public static void RememberProject(string? projectPath)
    {
        var path = (projectPath ?? "").Trim();
        if (path.Length == 0) return;
        try
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(LastProjectFile, JsonSerializer.Serialize(new LastProjectPayload(path)));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            // The memory is a convenience: its failure must never fail a selection.
        }
    }

    /// <summary>Clears the remembered project ("Forget the project"); best effort, like the remembering.</summary>
    public static void ForgetLastProject()
    {
        try { File.Delete(LastProjectFile); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The settings file of the project with that project file name (the rule of TiaMerge: settings belong to a
    /// project by its file name), or null when no project folder has settings for it. A file that cannot be read
    /// as settings is skipped.
    /// </summary>
    public static string? SettingsFileOfProjectFileName(string? projectFileName)
    {
        var wanted = Path.GetFileName(projectFileName ?? "");
        if (wanted.Length == 0) return null;
        foreach (var file in SettingsFiles())
        {
            try
            {
                var config = TiaMergeConfig.Load(file);
                if (string.Equals(Path.GetFileName(config.ProjectPath ?? ""), wanted, StringComparison.OrdinalIgnoreCase)) return file;
            }
            catch (Exception ex) when (ex is ConfigException || ex is IOException || ex is UnauthorizedAccessException)
            {
                // Not settings, or not readable: it is nobody's settings file.
            }
        }
        return null;
    }

    /// <summary>
    /// The settings file of a project, best match first: its own folder's settings.json when it exists and
    /// names the project; else a dated copy's settings, a folder whose project path has the same parent folder
    /// and file name (a fresh dated copy runs on the newest sibling's settings until it saves its own); else
    /// another project folder's settings that names the same project file name. The last rule is the old
    /// file-name rule, which cannot tell two different projects with the same file name apart — the settings
    /// screen says when the rules in use come from another folder, and saving in the project writes its own
    /// file, after which the other project's rules no longer reach it.
    /// </summary>
    public static string? SettingsFileOfProject(string? projectPath)
    {
        var own = SettingsFile(projectPath);
        if (NamesProject(own, projectPath)) return own;
        return BestDatedSibling(projectPath) ?? SettingsFileOfProjectFileName(Path.GetFileName(Full(projectPath)));
    }

    /// <summary>True when the settings file exists and names that project path as its own.</summary>
    private static bool NamesProject(string file, string? projectPath)
    {
        if (file.Length == 0 || !File.Exists(file)) return false;
        try
        {
            var config = TiaMergeConfig.Load(file);
            return PathUtil.SamePath(config.ProjectPath ?? "", Full(projectPath));
        }
        catch (Exception ex) when (ex is ConfigException || ex is IOException || ex is UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The newest settings of a dated copy of the same project: a settings file whose project path has the
    /// same parent folder and file name, ranked by the settings file's last write. Null when no sibling has
    /// settings.
    /// </summary>
    private static string? BestDatedSibling(string? projectPath)
    {
        var wanted = Full(projectPath);
        var name = Path.GetFileName(wanted);
        if (name.Length == 0) return null;
        string? best = null;
        var bestWritten = DateTime.MinValue;
        var own = SettingsFile(projectPath);
        foreach (var file in SettingsFiles())
        {
            if (PathUtil.SamePath(file, own)) continue;
            try
            {
                var other = Full(TiaMergeConfig.Load(file).ProjectPath ?? "");
                if (!BaselineReuse.SameProject(other, wanted)) continue;
                var written = File.GetLastWriteTimeUtc(file);
                if (best == null || written > bestWritten)
                {
                    best = file;
                    bestWritten = written;
                }
            }
            catch (Exception ex) when (ex is ConfigException || ex is IOException || ex is UnauthorizedAccessException)
            {
            }
        }
        return best;
    }

    /// <summary>Every settings.json under the root, by project folder name; a folder that cannot be read gives nothing.</summary>
    public static IReadOnlyList<string> SettingsFiles()
    {
        var result = new List<string>();
        if (!Directory.Exists(Root)) return result;
        var folders = new List<string>();
        try { folders.AddRange(Directory.GetDirectories(Root)); }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return result; }
        foreach (var folder in folders.OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
        {
            var file = Path.Combine(folder, SettingsFileName);
            if (File.Exists(file)) result.Add(file);
        }
        return result;
    }

    /// <summary>
    /// The settings of a project, as TiaMerge's tiamerge.json would have them: the project path, the TIA version,
    /// and "state" next to the file. The caller fills in the families.
    /// </summary>
    public static TiaMergeConfig NewConfig(string projectPath, int tiaVersion) => new()
    {
        ProjectPath = projectPath,
        TiaVersion = tiaVersion,
        StateDir = StateDirName
    };

    /// <summary>The settings a project gets when it is set up, as <see cref="Window.ProjectFolders"/>.</summary>
    public static Window.ProjectFolders FoldersFor(string? projectPath) => new(SettingsFile(projectPath), StateDirName);

    private static string Full(string? projectPath)
    {
        var text = (projectPath ?? "").Trim();
        try { return Path.GetFullPath(text); }
        catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
        {
            return text;
        }
    }

    private static string Hash(string text)
    {
        using var sha = SHA256.Create();
        var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text.ToUpperInvariant()));
        var hex = new StringBuilder(bytes.Length * 2);
        foreach (var b in bytes) hex.Append(b.ToString("x2"));
        return hex.ToString(0, 8);
    }
}
