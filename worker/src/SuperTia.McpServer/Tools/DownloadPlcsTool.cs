using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using SuperTia.Contracts;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

[McpServerToolType]
public static class DownloadPlcsTool
{
    [McpServerTool(Name = "download_plcs")]
    [Description(
        "Download (push) the PLC program to one, several, or ALL PLCs of a project — the batch " +
        "replacement for per-PLC manual downloads (a 14-24 PLC carousel project updates in ONE call). " +
        "confirm=false (default) = READ-ONLY readiness preview per PLC: download provider, connection " +
        "config, uncompiled blocks (named), PG/PC routes. confirm=true = downloads sequentially, one " +
        "result per PLC, continues past failures, summary at the end. Options mirror the TIA download " +
        "dialog (defaults: keep actual values, stop before, start after, consistent blocks only; active " +
        "tests are NOT cancelled unless abortActiveTests=true). Only PLCs — HMI panels cannot be " +
        "downloaded via Openness (use TIA's UI 'Download all devices' for panels).")]
    public static async Task<string> DownloadPlcs(
        OpennessWorkerClient workerClient,
        [Description("PLC names (device or software names, comma/space separated). Null/empty = ALL PLCs of the open project.")] string? plcNames = null,
        [Description("TIA version (16/18/21).")] int? tiaVersion = null,
        [Description("false = readiness preview only (nothing is downloaded); true = perform the downloads.")] bool confirm = false,
        [Description("Keep actual DB values (default true). false reinitializes DBs including retain memory.")] bool? keepActualValues = null,
        [Description("Start the PLC after download (default true).")] bool? startAfterDownload = null,
        [Description("Stop the PLC before download (default true).")] bool? stopBeforeDownload = null,
        [Description("Only download when all blocks are compiled (default true).")] bool? consistentBlocksOnly = null,
        [Description("Cancel active tests/commissioning sessions on the CPU (default false — someone may be working).")] bool? abortActiveTests = null,
        [Description("Optional PLC password for protected CPUs.")] string? password = null,
        [Description("PG/PC interface name (substring match, e.g. 'TAP-Windows Adapter V9') — use when automatic route picking fails, e.g. the plant is behind a VPN/TAP adapter whose subnet shares nothing with the PLC subnet. Find the available names in a readiness preview's routeInterfaces.")] string? pgPcInterface = null,
        [Description("Auto-compile stale (uncompiled) blocks/types before the download — block-scoped, seconds each; a failing compile aborts BEFORE any CPU is touched. Default true.")] bool autoCompile = true,
        [Description("Download scope: 'changed' (default — only FC/OB changes and DBs EDITED since the last download transfer; unchanged DBs are shielded out and keep their online values; first download = baseline, everything transfers) or 'consistent' (whole program, every DB reinitializes).")] string downloadScope = "changed",
        [Description("Value protect (default true): global DB values are snapshotted over the S7 protocol before the download and written back byte-exactly after — live values survive the transfer. DBs whose structure changed keep their new start values and are named.")] bool valueProtect = true)
    {
        // Resolve the target list: explicit names, or every PLC of the open project. Uses the
        // LIGHT scan (composition counting, no per-block attribute reads) — list_plcs walks a
        // cold project slowly enough to time out a whole batch preview.
        List<string> targets;
        if (!string.IsNullOrWhiteSpace(plcNames))
        {
            targets = plcNames.Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
        }
        else
        {
            var scanJson = await workerClient.ScanProjectAsync(tiaVersion, TimeSpan.FromSeconds(180)).ConfigureAwait(false);
            if (scanJson.StartsWith("Error:", System.StringComparison.Ordinal))
            {
                return scanJson;
            }
            targets = JsonSerializer.Deserialize<ScanPayload>(scanJson, JsonOptions)?.PlcDevices?
                          .Select(p => p.DeviceName).Where(n => !string.IsNullOrWhiteSpace(n)).ToList()
                      ?? new List<string>();
            if (targets.Count == 0)
            {
                return "Error: no PLCs found in the open project.";
            }
        }

        var results = new List<PlcDownloadResultInfo>(targets.Count);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        foreach (var plc in targets)
        {
            var json = await workerClient.DownloadPlcAsync(
                plc, confirm, projectPath: null, tiaVersion,
                keepActualValues, startAfterDownload, stopBeforeDownload,
                consistentBlocksOnly, abortActiveTests, password, pgPcInterface, autoCompile, downloadScope, valueProtect).ConfigureAwait(false);

            if (json.StartsWith("Error:", System.StringComparison.Ordinal))
            {
                results.Add(new PlcDownloadResultInfo
                {
                    PlcName = plc,
                    Mode = confirm ? "apply" : "preview",
                    Ok = false,
                    Message = json["Error: ".Length..]
                });
                continue; // one unreachable/busy PLC never aborts the batch
            }

            var result = JsonSerializer.Deserialize<PlcDownloadResultInfo>(json, JsonOptions);
            if (result is not null)
            {
                results.Add(result);
            }
        }

        var okCount = results.Count(r => r.Ok);
        var summary = new
        {
            mode = confirm ? "apply" : "preview",
            total = results.Count,
            ok = okCount,
            failed = results.Count - okCount,
            seconds = Math.Round(sw.Elapsed.TotalSeconds, 1),
            results,
        };
        return JsonSerializer.Serialize(summary, JsonOptions);
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private sealed class ScanPayload
    {
        public List<PlcEntry> PlcDevices { get; set; } = new();
    }

    private sealed class PlcEntry
    {
        public string DeviceName { get; set; } = "";
    }
}
