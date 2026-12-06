using SuperTia.McpServer.Tools;

namespace SuperTia.McpServer.Diagnostics.Checks;

/// <summary>Whether the running TIA Portal windows respond: a modal dialog (for example the
/// 10 GB memory-limit box) or a frozen window freezes every Openness call while process-only
/// checks stay green. Host-side Win32 read-only queries — no Openness attach, never a wait.
/// No TIA Portal runs → Info (idle machine, nothing wrong).</summary>
public sealed class TiaPortalWindowCheck(Func<IReadOnlyList<PortalWindowProbe.PortalWindowReading>> probe) : IDiagnosticCheck
{
    public string Id => "tia-windows";

    public DiagnosticCheckResult Run()
    {
        var readings = probe();
        if (readings.Count == 0)
        {
            return DiagnosticCheckResult.Create(
                Id,
                DiagnosticStatus.Info,
                "No TIA Portal window could be examined (no TIA Portal process is running).",
                new[] { "windows: 0" });
        }

        var blocked = readings
            .Where(reading => reading.Verdict.State is not (PortalWindowProbe.Verdict.Healthy or PortalWindowProbe.Verdict.Unknown))
            .ToList();
        if (blocked.Count > 0)
        {
            return DiagnosticCheckResult.Create(
                Id,
                DiagnosticStatus.Warn,
                $"{blocked.Count} TIA Portal window(s) are blocked or under memory pressure — Openness calls will hang or time out until it is resolved.",
                blocked
                    .Select(reading => $"V{reading.Facts.MajorVersion}: {reading.Verdict.Detail}")
                    .ToArray());
        }

        return DiagnosticCheckResult.Create(
            Id,
            DiagnosticStatus.Ok,
            $"{readings.Count} TIA Portal window(s) healthy.",
            readings.Select(reading => $"V{reading.Facts.MajorVersion}: {reading.Verdict.Detail}").ToArray());
    }
}
