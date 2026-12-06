using System.ComponentModel;
using ModelContextProtocol.Server;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer.Tools;

[McpServerToolType]
public static class WorkerStatusTool
{
    [McpServerTool(Name = "worker_status")]
    [Description(
        "Report whether the TIA Openness worker process is alive, which TIA version it was " +
        "spawned for, whether it has ever been started, and per TIA version what is in flight, " +
        "how many calls are waiting, and what the TIA Portal window shows (a modal dialog or a " +
        "frozen window means tools will wait or time out). Use this to diagnose slowness or " +
        "errors (a dead worker is auto-respawned on the next call, so 'not alive' just means " +
        "no call has run since the last exit/timeout). Does not touch TIA Portal: read-only " +
        "process and window queries, no Openness attach, nothing waits.")]
    public static string Status(OpennessWorkerClient workerClient)
    {
        var s = workerClient.GetStatus();
        var state = s.IsAlive ? "alive" : s.EverStarted ? "stopped (will respawn on next call)" : "not started";
        var version = s.TiaVersion == 0 ? "auto-detect" : $"V{s.TiaVersion}";
        var text =
            $"TIA Openness worker: {state}\n" +
            $"TIA version: {version}\n" +
            $"Ever started: {s.EverStarted}";
        if (s.BusyVersions is { Count: > 0 })
        {
            text += "\n" + string.Join("\n", s.BusyVersions.Select(b =>
            {
                var busy = b.IsBusy
                    ? $"busy with {b.InFlightMethod ?? "a call"} ({b.SecondsInFlight} s in flight, {b.Waiting} call(s) waiting)"
                    : "idle";
                var window = b.WindowDetail is null ? string.Empty : $" — TIA window: {b.WindowDetail}";
                return $"V{b.TiaVersion}: {busy}{window}";
            }));
        }

        return text;
    }
}
