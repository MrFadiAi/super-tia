using System.Security.Cryptography;
using System.Text;
using SuperTia.Merge.Config;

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
