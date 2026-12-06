using System.ComponentModel;
using System.Text.Json;
using Microsoft.Win32;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Trust;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

[McpServerToolType]
public static class ScanOpenProjectsTool
{
    // Per-version scan timeout. The scan itself is a lightweight count-only walk (ProjectScanReader - no per-block
    // attribute reads), but a freshly-copied project that TIA has not indexed yet can still enumerate slowly. A
    // TIA Portal that trusts the worker and does not answer in this time waits for an answer in one of its own
    // windows; one that does not trust it never gets here (see the allow list below). When a version's enumeration
    // stalls, the other versions' results still show instead of freezing the whole scan — the versions run in
    // parallel, each with the worker of its own.
    private static readonly TimeSpan ScanTimeout = TimeSpan.FromSeconds(120);

    [McpServerTool(Name = "scan_open_projects")]
    [Description("Scan all installed TIA Portal versions for open projects. Returns a combined list of projects from every running TIA Portal instance across all versions (V16, V18, V21, etc.). A TIA Portal that does not trust Super Tia yet is not asked: its entry says so (needsApproval) and what to do.")]
    public static async Task<string> ScanOpenProjects(
        OpennessWorkerClient workerClient,
        [Description("Only this TIA Portal version, by its major number (for example 21). Leave it out for every installed version.")]
        int? tiaVersion = null,
        [Description("Connect although TIA Portal does not trust Super Tia yet, so that it asks the person at the screen; \"Yes to all\" there puts Super Tia on TIA Portal's allow list. Needs tiaVersion: one TIA Portal is asked at a time.")]
        bool askTrust = false)
    {
        if (askTrust && tiaVersion is null)
        {
            return "Error: askTrust needs tiaVersion: one TIA Portal is asked at a time.";
        }

        // Step 1: the installed versions from the registry, and the ones that run now from the processes — both
        // without any worker process or Openness attach (this is what makes the scan fast: a computer without a
        // running TIA Portal is answered at once).
        var installed = InstalledMajors();
        var running = PortalProcesses.RunningMajors();
        var versions = (tiaVersion is null
                ? installed.Where(running.Contains)
                : [tiaVersion.Value])
            .Order()
            .ToList();

        if (versions.Count == 0)
        {
            // Nothing runs: no project can be open, and no version is asked anything.
            return JsonSerializer.Serialize(new { projects = Array.Empty<object>() });
        }

        // Step 2: scan the versions in parallel, each with the worker of its own (one worker per version in the
        // host, one lock per worker — see OpennessWorkerClient). A version whose TIA Portal is busy answers late
        // or not at all; its result carries the error and the other versions still show.
        var scans = versions
            .Select(version => ScanOne(workerClient, version, askTrust))
            .ToList();
        var results = await Task.WhenAll(scans).ConfigureAwait(false);

        return JsonSerializer.Serialize(new
        {
            projects = results
        }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }

    /// <summary>One version's scan: not asked when it does not trust the worker, its error carried as it is, its
    /// payload mapped with the version stamped in.</summary>
    private static async Task<ScannedProject> ScanOne(OpennessWorkerClient workerClient, int version, bool askTrust)
    {
        var displayName = "TIA Portal V" + version;
        // A version Super Tia has no worker build for must not ride a newer build and come back stamped
        // with the requested version: V15.1 is installed on machines like this one, and asking for it used
        // to answer the V21 project labeled "version": 15 — a false fact about the machine.
        if (version < 16)
        {
            Console.Error.WriteLine($"[SCAN] {displayName}: Super Tia has no worker build for it");
            return new ScannedProject
            {
                Error = "Error: Super Tia has no worker build for TIA Portal V" + version
                    + " (builds exist for V16, V17-V20 and V21+). Its projects cannot be read.",
                NeedsApproval = false,
                Version = version,
                DisplayName = displayName
            };
        }

        try
        {
            // A TIA Portal that would ask whether Super Tia may connect is not asked, unless the call says so:
            // the question waits for the person at the screen.
            var trust = OpennessWorkerClient.TrustOf(version);
            if (!askTrust && trust == TrustState.Asks)
            {
                Console.Error.WriteLine($"[SCAN] {displayName}: does not trust the worker; not asked");
                return new ScannedProject
                {
                    Error = "Error: " + TrustQuestion.Text(version),
                    NeedsApproval = true,
                    Version = version,
                    DisplayName = displayName
                };
            }

            Console.Error.WriteLine($"[SCAN] Scanning {displayName}...");
            var scanResult = await workerClient.ScanProjectAsync(version, askTrust ? TrustQuestion.Wait : ScanTimeout, askTrust).ConfigureAwait(false);

            if (scanResult.StartsWith("Error:", StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"[SCAN] {displayName}: {scanResult}");
                // Asked, and no answer in time: TIA Portal still asks in its window, or it is busy. TIA Portal was
                // told to remember the answer, the version is trusted from now on and the next scan connects.
                var stillAsks = askTrust && OpennessWorkerClient.TrustOf(version) == TrustState.Asks;
                return new ScannedProject
                {
                    Error = stillAsks
                        ? $"Error: TIA Portal V{version} did not answer in {TrustQuestion.Wait.TotalSeconds} s. Look at its window: it asks whether Super Tia may connect (click Yes to all there), then look again."
                        : scanResult,
                    NeedsApproval = stillAsks,
                    Version = version,
                    DisplayName = displayName
                };
            }

            var project = ScanResultMapper.Map(scanResult, version, displayName);
            Console.Error.WriteLine($"[SCAN] {displayName}: found project with {project.DeviceCount} devices, {project.BlockCount} blocks");
            return project;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SCAN] {displayName} exception: {ex.Message}");
            return new ScannedProject
            {
                Error = $"Error scanning V{version}: {ex.Message}",
                Version = version,
                DisplayName = displayName
            };
        }
    }

    /// <summary>The major numbers of the installed TIA Portal versions, from the Openness registry keys
    /// ("16.0" → 16), the way the trust gate reads them. No worker process is started for this.</summary>
    private static IReadOnlyList<int> InstalledMajors()
    {
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Siemens\Automation\Openness");
            if (root is null) return [];

            return root.GetSubKeyNames()
                .Select(name => name.Split('.')[0])
                .Select(name => int.TryParse(name, out var major) ? major : 0)
                .Where(major => major > 0)
                .Distinct()
                .Order()
                .ToList();
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or System.IO.IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
