using SuperTia.Contracts;

namespace SuperTia.McpServer.Diagnostics.Checks;

/// <summary>The stable starter (SuperTia.Worker.exe) and the three version assemblies
/// (v16\, v18\, v21\SuperTia.Openness.dll) must exist, and the version assemblies must not be MUCH
/// older than the host exe — a stale version assembly means a build was copy-locked while the app
/// ran (MSB302x), which is exactly the "rebuilt but behavior unchanged" trap. Minutes of skew is
/// normal (the build produces them first, host last); only skew beyond <see cref="StalenessThreshold"/>
/// warns. The starter is only checked for presence: it is byte-identical between Super Tia releases
/// by design, so its age says nothing. Probes the layout folder beside the host first (what the host
/// launches when deployed), then the stable copy two folders above the host, then the repo bin
/// dirs.</summary>
public sealed class WorkerBinariesCheck(
    IFileSystemProbe fileSystem,
    string repoRoot,
    string hostExePath) : IDiagnosticCheck
{
    /// <summary>Starter exe name — the one file TIA Portal trusts (see <see cref="WorkerLayout"/>).</summary>
    internal const string StarterExeName = WorkerLayout.StarterExeName;

    /// <summary>Assembly name every version build produces (each in its own v&lt;nn&gt; folder).</summary>
    internal const string OpennessDllName = "SuperTia.Openness.dll";

    /// <summary>Version folders shipped beside the starter — mirrors
    /// OpennessWorkerClient.WorkerIdentityForVersion (16 -> v16, 17..20 -> v18, 21+ -> v21).</summary>
    internal static readonly string[] VersionFolders = ["v16", "v18", "v21"];

    public string Id => "worker-binaries";

    public DiagnosticCheckResult Run()
    {
        var evidence = new List<string> { $"host exe: {hostExePath}" };
        var hostMtime = fileSystem.GetLastWriteTimeUtc(hostExePath);
        evidence.Add($"host lastWrite: {hostMtime?.ToString("yyyy-MM-dd HH:mm:ss") ?? "(missing)"}");

        var worst = DiagnosticStatus.Ok;

        var starterPath = FindStarterPath(fileSystem, repoRoot, hostExePath);
        if (starterPath is null)
        {
            worst = DiagnosticStatus.Warn;
            evidence.Add($"{StarterExeName}: NOT FOUND — reinstall Super Tia (close it first)");
        }
        else
        {
            evidence.Add($"{StarterExeName}: {starterPath}");
        }

        foreach (var folder in VersionFolders)
        {
            var label = $"{folder}\\{OpennessDllName}";
            var path = FindOpennessDllPath(fileSystem, repoRoot, Path.GetDirectoryName(hostExePath), folder);
            if (path is null)
            {
                worst = DiagnosticStatus.Warn;
                evidence.Add($"{label}: NOT FOUND — reinstall Super Tia (close it first)");
                continue;
            }

            var mtime = fileSystem.GetLastWriteTimeUtc(path);
            var (stale, reason) = EvaluateStaleness(mtime, hostMtime);
            if (stale)
            {
                worst = DiagnosticStatus.Warn;
            }

            evidence.Add($"{label}: {path}");
            evidence.Add($"  lastWrite: {mtime?.ToString("yyyy-MM-dd HH:mm:ss") ?? "(unreadable)"}");
            if (reason is not null)
            {
                evidence.Add($"  {reason}");
            }
        }

        var summary = worst == DiagnosticStatus.Warn
            ? "One or more worker files are missing or stale — reinstall Super Tia (close it first); when the starter changed, run `supertia tia approve` again."
            : "Worker starter and all three version assemblies are present and current with the host exe.";

        return DiagnosticCheckResult.Create(Id, worst, summary, evidence);
    }

    /// <summary>Skew below this is normal single-build ordering, not staleness: a solution build
    /// (and the app's own launch build) compiles/copies the version assemblies FIRST and links the
    /// host LAST, so a freshly built version assembly is always minutes older than the host. Real
    /// copy-lock staleness (MSB302x — assembly on disk from days ago, host from just now) is
    /// hours/days.</summary>
    internal static readonly TimeSpan StalenessThreshold = TimeSpan.FromMinutes(10);

    /// <summary>Pure staleness verdict: a version assembly older than the host exe by more than
    /// <see cref="StalenessThreshold"/> is stale (a build copied the host but skipped the
    /// copy-locked assembly). Minutes of skew is normal build ordering; unknown times are not
    /// judged (the missing-file case is handled by the caller).</summary>
    internal static (bool Stale, string? Reason) EvaluateStaleness(DateTimeOffset? workerMtimeUtc, DateTimeOffset? hostMtimeUtc)
    {
        if (workerMtimeUtc is null || hostMtimeUtc is null)
        {
            return (false, null);
        }

        var skew = hostMtimeUtc.Value - workerMtimeUtc.Value;
        return skew > StalenessThreshold
            ? (true, $"STALE — older than the host exe by {(int)skew.TotalMinutes} min (threshold {StalenessThreshold.TotalMinutes} min); a build was copy-locked while the app ran. Close Super Tia and rebuild (or reinstall); when the starter changed, run `supertia tia approve`")
            : (false, null);
    }

    /// <summary>Candidate paths for the starter, in launch-priority order: beside the host (the
    /// layout folder), then two folders above the host (the stable copy of Super Tia), then the repo
    /// Debug, then the repo Release bin folder.</summary>
    internal static string? FindStarterPath(
        IFileSystemProbe fileSystem,
        string repoRoot,
        string hostExePath)
    {
        var hostDirectory = Path.GetDirectoryName(hostExePath);
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(hostDirectory))
        {
            candidates.Add(Path.Combine(hostDirectory, StarterExeName));
            if (WorkerLayout.FindStarter(hostDirectory, fileSystem.FileExists) is { } kept) candidates.Add(kept);
        }

        candidates.Add(Path.Combine(repoRoot, "bin", "Debug", StarterExeName));
        candidates.Add(Path.Combine(repoRoot, "bin", "Release", StarterExeName));

        return candidates.FirstOrDefault(fileSystem.FileExists);
    }

    /// <summary>Candidate paths for one version assembly, in launch-priority order: the
    /// <paramref name="folder"/> beside the host (the starter loads it from there, also when the starter
    /// itself lies two folders above the host), then the repo Debug and Release bin folders.</summary>
    internal static string? FindOpennessDllPath(
        IFileSystemProbe fileSystem,
        string repoRoot,
        string? hostDirectory,
        string folder)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(hostDirectory))
        {
            candidates.Add(Path.Combine(hostDirectory, folder, OpennessDllName));
        }

        candidates.Add(Path.Combine(repoRoot, "bin", "Debug", folder, OpennessDllName));
        candidates.Add(Path.Combine(repoRoot, "bin", "Release", folder, OpennessDllName));

        return candidates.FirstOrDefault(fileSystem.FileExists);
    }
}
