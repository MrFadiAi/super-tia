using System;
using System.IO;

namespace SuperTia.Contracts;

public sealed class ProjectSessionBinding
{
    private string? _boundProjectPath;

    public ProjectSessionBinding(string? startupProjectPath)
    {
        _boundProjectPath = Normalize(startupProjectPath);
    }

    public string? BoundProjectPath => _boundProjectPath;

    /// <summary>
    /// The bound path while its file still exists on disk. A binding to a file that has vanished is
    /// released at once (with a note on stderr): a stale or mangled binding must never veto correct calls
    /// or hijack pathless ones - it once poisoned a whole worker host for half an hour.
    /// </summary>
    private string? LiveBoundPath
    {
        get
        {
            var bound = _boundProjectPath;
            if (bound != null && !File.Exists(bound))
            {
                Console.Error.WriteLine("[BINDING] the bound project file is not on disk any more; releasing the binding: " + bound);
                _boundProjectPath = null;
                return null;
            }

            return bound;
        }
    }

    /// <summary>
    /// Check if a path looks like a TIA Portal project file (.ap16, .ap18, .ap19, .ap21, etc.).
    /// This prevents PLC device names like "PLF_01A_PLC_SNIJTOOL" from being auto-bound as project paths.
    /// </summary>
    private static bool LooksLikeProjectFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        var ext = Path.GetExtension(path).ToLowerInvariant();
        // TIA Portal project files have extensions like .ap16, .ap18, .ap19, .ap21
        return ext.Length >= 4
            && ext.StartsWith(".ap", StringComparison.Ordinal)
            && char.IsDigit(ext[3]);
    }

    public bool TryResolve(string? requestedProjectPath, out string? effectiveProjectPath, out string? error)
    {
        effectiveProjectPath = null;
        error = null;

        var requested = Normalize(requestedProjectPath);
        if (requested is null)
        {
            effectiveProjectPath = LiveBoundPath;
            return true;
        }

        if (_boundProjectPath is null)
        {
            // Only a path that looks like a project file AND exists on disk becomes the binding; a
            // mangled or stale string is used for this one call but never persisted, so it cannot veto
            // any later call. PLC/device names pass through without being persisted either way.
            if (LooksLikeProjectFile(requested) && File.Exists(requested))
            {
                _boundProjectPath = requested;
            }
            effectiveProjectPath = requested;
            return true;
        }

        if (PathsMatch(LiveBoundPath, requested))
        {
            effectiveProjectPath = LiveBoundPath;
            return true;
        }

        // An explicit path that exists on disk FOLLOWS: the binding switches to it. The plugin
        // injects each chat session's own bound path on calls that name none, so the last explicit
        // path is the caller's own project - following it is what lets several chats on one server
        // work at once (each chat's reads attach the instance that holds its project). A path that
        // does not exist on disk cannot be attached, so it is refused; the refusal names what
        // stayed bound.
        if (File.Exists(requested))
        {
            _boundProjectPath = requested;
            effectiveProjectPath = requested;
            return true;
        }

        effectiveProjectPath = null;
        error = $"Project file does not exist on disk: '{requested}'. The session stays bound to '{LiveBoundPath}'.";
        return false;
    }

    /// <summary>Case-insensitive equality that ignores the difference between the two separators.</summary>
    private static bool PathsMatch(string? left, string? right)
    {
        if (left is null || right is null)
        {
            return false;
        }

        return string.Equals(left.Replace('/', '\\'), right.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);
    }

    public bool Bind(string projectPath, bool forceRebind, out string? error)
    {
        error = null;

        var requested = Normalize(projectPath);
        if (requested is null)
        {
            error = "Project path is required.";
            return false;
        }

        if (!File.Exists(requested))
        {
            error = "Project file does not exist on disk: '" + requested + "'.";
            return false;
        }

        var bound = LiveBoundPath;

        if (bound is null ||
            PathsMatch(bound, requested) ||
            forceRebind)
        {
            _boundProjectPath = requested;
            return true;
        }

        var boundProjectPath = bound ?? string.Empty;
        error = $"This MCP session is already bound to project '{boundProjectPath}' and cannot use '{requested}'. Rebind with open_project and forceRebind=true.";
        return false;
    }

    public bool Clear(string? projectPath, out string? error)
    {
        error = null;

        var requested = Normalize(projectPath);
        var bound = LiveBoundPath;
        if (requested is not null &&
            bound is not null &&
            !PathsMatch(bound, requested))
        {
            error = $"This MCP session is already bound to project '{bound}' and cannot clear '{requested}'.";
            return false;
        }

        _boundProjectPath = null;
        return true;
    }

    private static string? Normalize(string? projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
        {
            return null;
        }

        return projectPath!.Trim();
    }
}
