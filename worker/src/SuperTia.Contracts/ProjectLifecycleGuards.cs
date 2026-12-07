using System.Globalization;
using System.Text.RegularExpressions;

namespace SuperTia.Contracts;

/// <summary>Pure guards for the project lifecycle tools: the project-open-anywhere precheck, the
/// retrieve destination rules, the archive-file glob and the preview honesty notes. Everything
/// here is culture-invariant and non-throwing; the worker host and the MCP tools share one
/// vocabulary so previews can state exactly what the apply will enforce.</summary>
public static partial class ProjectLifecycleGuards
{
    private static readonly Regex ZapRegex = new Regex(@"\.zap(\d{2})$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Path equality the way the worker host compares them: case-insensitive, both separators.</summary>
    public static bool SamePath(string? left, string? right)
    {
        if (left is null || right is null) return false;
        return string.Equals(
            left.Replace('/', '\\'),
            right.Replace('/', '\\'),
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The open-project path that holds the requested project, or null. Case-insensitive
    /// on both separators so a probe list of instance paths matches the request's project path.</summary>
    public static string? FindOpenInstance(IEnumerable<string?> instancePaths, string projectPath)
    {
        foreach (var path in instancePaths)
        {
            if (SamePath(path, projectPath)) return path;
        }
        return null;
    }

    /// <summary>The TIA major version encoded in a .zapNN extension, or null when the extension is
    /// not an archive extension (.zap16/.zap18/.zap21 - exactly two digits).</summary>
    public static int? ZapVersion(string zapPath)
    {
        var m = ZapRegex.Match(zapPath);
        if (!m.Success) return null;
        return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    /// <summary>Refusal when the .zap cannot be retrieved: missing file, wrong extension, or a
    /// version the worker of this call cannot state. Null when acceptable.</summary>
    public static string? ValidateRetrieveZap(string? zapPath)
    {
        if (string.IsNullOrWhiteSpace(zapPath))
            return "zapPath is required: the .zap16/.zap18/.zap21 archive file to retrieve.";
        if (!File.Exists(zapPath))
            return $"Archive file does not exist: '{zapPath}'.";
        if (ZapVersion(zapPath) is null)
            return $"'{Path.GetFileName(zapPath)}' is not a TIA Portal archive (a .zapNN extension with two digits is required, e.g. .zap18).";
        return null;
    }

    /// <summary>Refusal when the retrieve destination cannot take the project: an existing file,
    /// a non-empty folder, or a folder that already holds a project file. Null when acceptable.</summary>
    public static string? ValidateRetrieveDestination(string? retrieveDirectory)
    {
        if (string.IsNullOrWhiteSpace(retrieveDirectory))
            return "retrieveDirectory is required: an existing (or creatable) folder for the retrieved project.";
        if (File.Exists(retrieveDirectory))
            return $"The retrieve destination is a file, not a folder: '{retrieveDirectory}'.";
        if (!Directory.Exists(retrieveDirectory)) return null; // creatable
        var entries = Directory.EnumerateFileSystemEntries(retrieveDirectory);
        using var e = entries.GetEnumerator();
        if (e.MoveNext())
        {
            return $"The retrieve destination '{retrieveDirectory}' is not empty (its first entry: '{Path.GetFileName(e.Current)}'). " +
                   "Retrieve into a fresh folder - TIA creates its own subfolder inside it.";
        }
        return null;
    }

    /// <summary>Same-named-project refusal: the retrieved project's folder must not already contain
    /// a project file with the archive's name. Null when acceptable.</summary>
    public static string? SameNamedProject(string? retrieveDirectory, string zapPath)
    {
        if (string.IsNullOrWhiteSpace(retrieveDirectory) || !Directory.Exists(retrieveDirectory)) return null;
        var stem = Path.GetFileName(zapPath);
        var dot = stem.IndexOf('.');
        if (dot > 0) stem = stem.Substring(0, dot);
        foreach (var file in Directory.EnumerateFiles(retrieveDirectory))
        {
            var name = Path.GetFileName(file);
            var nameDot = name.IndexOf('.');
            var nameStem = nameDot > 0 ? name.Substring(0, nameDot) : name;
            if (string.Equals(nameStem, stem, StringComparison.OrdinalIgnoreCase)
                && Regex.IsMatch(name, @"\.ap\d{2}$", RegexOptions.IgnoreCase))
            {
                return $"The destination already holds a project named '{name}' for this archive. " +
                       "Retrieve into a fresh folder instead.";
            }
        }
        return null;
    }

    /// <summary>Pick the archive file TIA actually wrote: it appends the version to the name
    /// (name.zap18), so the exact name rarely matches. Longest matching stem wins; null when none.</summary>
    public static string? PickArchiveFile(IEnumerable<string> files, string archiveName)
    {
        var stem = Path.GetFileNameWithoutExtension(archiveName);
        string? best = null;
        var bestLen = -1;
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            if (!ZapRegex.IsMatch(name)) continue;
            var lastDot = name.LastIndexOf('.');
            var nameStem = lastDot > 0 ? name.Substring(0, lastDot) : name;
            if (!nameStem.StartsWith(stem, StringComparison.OrdinalIgnoreCase)) continue;
            if (nameStem.Length > bestLen)
            {
                best = file;
                bestLen = nameStem.Length;
            }
        }
        return best;
    }

    /// <summary>The preview honesty note for archive/save-as on a modified project. Null when the
    /// project is clean (or the status carried no IsModified answer).</summary>
    public static string? ModifiedProjectWarning(bool? isModified, bool saveBeforeArchive)
    {
        if (isModified != true) return null;
        return saveBeforeArchive
            ? "The project has unsaved changes: saveBeforeArchive=true will SAVE those pending changes into the live project before archiving."
            : "The project has unsaved changes: saveBeforeArchive=false will FAIL on a modified project (TIA refuses to archive unsaved state). Preview the project status and save explicitly first, or set saveBeforeArchive=true.";
    }
}
