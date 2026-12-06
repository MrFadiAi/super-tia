namespace SuperTia.McpServer.Diagnostics.Checks;

/// <summary>Host vs worker assembly versions — a mismatch means a half-updated install (one file
/// rebuilt, the other left behind). Compares the host with the stable starter and with each of the
/// three version assemblies. Warn, not Fail: mixed versions often still work.</summary>
public sealed class HostWorkerVersionCheck(
    IEnvironmentInfo env,
    IFileSystemProbe fileSystem,
    string repoRoot) : IDiagnosticCheck
{
    public string Id => "host-worker-version";

    public DiagnosticCheckResult Run()
    {
        var hostVersion = env.HostVersion;
        var evidence = new List<string> { $"host: {hostVersion}" };

        var hostExePath = env.HostExePath ?? Path.Combine(env.BaseDirectory, "SuperTia.McpServer.exe");
        var worst = DiagnosticStatus.Ok;

        // Stable starter (beside the host, else two folders above it).
        var starterPath = WorkerBinariesCheck.FindStarterPath(fileSystem, repoRoot, hostExePath);
        if (starterPath is null)
        {
            evidence.Add($"{WorkerBinariesCheck.StarterExeName}: (not found — skipped)");
        }
        else
        {
            worst = Worse(worst, evidence, WorkerBinariesCheck.StarterExeName, fileSystem.GetFileVersion(starterPath), hostVersion);
        }

        // Version assemblies (v16\, v18\, v21\SuperTia.Openness.dll beside the host).
        foreach (var folder in WorkerBinariesCheck.VersionFolders)
        {
            var path = WorkerBinariesCheck.FindOpennessDllPath(fileSystem, repoRoot, Path.GetDirectoryName(hostExePath), folder);
            if (path is null)
            {
                evidence.Add($"{folder}\\{WorkerBinariesCheck.OpennessDllName}: (not found — skipped)");
                continue;
            }

            worst = Worse(worst, evidence, $"{folder}\\{WorkerBinariesCheck.OpennessDllName}", fileSystem.GetFileVersion(path), hostVersion);
        }

        return worst == DiagnosticStatus.Warn
            ? DiagnosticCheckResult.Create(
                Id,
                DiagnosticStatus.Warn,
                "Host and worker versions do not match — rebuild the WHOLE solution (a stale worker from an older build is still on disk).",
                evidence)
            : DiagnosticCheckResult.Create(
                Id,
                worst,
                "Host and worker versions agree.",
                evidence);
    }

    private static DiagnosticStatus Worse(DiagnosticStatus worst, List<string> evidence, string label, string? workerVersion, string? hostVersion)
    {
        var (compatible, detail) = EvaluateMatch(hostVersion, workerVersion);
        evidence.Add($"{label}: {workerVersion ?? "(no version)"} — {detail}");
        return compatible ? worst : DiagnosticStatus.Warn;
    }

    /// <summary>Pure: compare major versions (the part that matters for protocol compatibility);
    /// unparsable versions are a Warn-grade mismatch, never a crash.</summary>
    internal static (bool Compatible, string Detail) EvaluateMatch(string? hostVersion, string? workerVersion)
    {
        if (!TryParseMajor(hostVersion, out var hostMajor))
        {
            return (false, $"host version '{hostVersion ?? "(null)"}' could not be parsed");
        }

        if (!TryParseMajor(workerVersion, out var workerMajor))
        {
            return (false, $"worker version '{workerVersion ?? "(null)"}' could not be parsed");
        }

        return hostMajor == workerMajor
            ? (true, $"major versions agree ({hostMajor})")
            : (false, $"major version differs (host {hostMajor} vs worker {workerMajor}) — rebuild the whole solution");
    }

    private static bool TryParseMajor(string? version, out int major)
    {
        major = 0;
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        var span = version.AsSpan();
        var dot = span.IndexOf('.');
        var majorSpan = dot < 0 ? span : span[..dot];
        return int.TryParse(majorSpan, out major) && major > 0;
    }
}
