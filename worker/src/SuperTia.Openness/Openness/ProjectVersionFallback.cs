namespace SuperTia.Openness.Openness;

/// <summary>The honest version of a project status: the Openness value when it answers, else the
/// serving worker's detected TIA version, else the version in the project file extension (.ap16
/// etc.). project.Version comes back empty in practice, so get_project_status would otherwise
/// report version:"" (A13).</summary>
internal static class ProjectVersionFallback
{
    public static string? FallbackVersion(string? opennessVersion, int? detectedMajor, string? projectPath)
    {
        if (!string.IsNullOrWhiteSpace(opennessVersion)) return opennessVersion;
        if (detectedMajor is { } major) return "V" + major;
        if (projectPath is null) return null;
        var ext = System.IO.Path.GetExtension(projectPath);
        return ext.Length >= 4 && ext.StartsWith(".ap", StringComparison.Ordinal) && char.IsDigit(ext[3])
            ? "V" + ext.Substring(3)
            : null;
    }
}
