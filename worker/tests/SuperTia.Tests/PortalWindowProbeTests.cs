using SuperTia.McpServer.Diagnostics;
using Xunit;
using SuperTia.McpServer.Diagnostics.Checks;
using SuperTia.McpServer.Tools;
using SuperTia.McpServer.Worker;

namespace SuperTia.Tests;

/// <summary>Pure tests for the Win32 probe's classifier, the busy message, and the doctor window
/// check — all without real windows or a real TIA Portal.</summary>
public class PortalWindowProbeTests
{
    private static PortalWindowProbe.WindowFacts Facts(
        bool hasMain = true,
        bool enabled = true,
        bool hung = false,
        long workingSet = 0,
        int popups = 0,
        int version = 18) => new(
        ProcessId: 4242,
        HasMainWindow: hasMain,
        MainWindowEnabled: enabled,
        MainWindowHung: hung,
        MainWindowVisible: true,
        EnabledOwnedPopups: popups,
        WorkingSet64: workingSet,
        MajorVersion: version,
        ExecutablePath: $@"C:\Program Files\Siemens\Automation\Portal V{version}\Bin\Siemens.Automation.Portal.exe");

    [Fact]
    public void Modal_Disabled_Main_Window_Is_Detected()
    {
        var verdict = PortalWindowProbe.Classify(Facts(enabled: false));
        Assert.Equal(PortalWindowProbe.Verdict.Modal, verdict.State);
        Assert.Contains("disabled", verdict.Detail);
        Assert.Contains("modal dialog", verdict.Detail);
    }

    [Fact]
    public void Modal_Counts_Open_Dialogs()
    {
        var verdict = PortalWindowProbe.Classify(Facts(enabled: false, popups: 3));
        Assert.Equal(PortalWindowProbe.Verdict.Modal, verdict.State);
        Assert.Contains("3 dialog window(s)", verdict.Detail);
    }

    [Fact]
    public void Hung_Window_Is_NotPumping()
    {
        var verdict = PortalWindowProbe.Classify(Facts(hung: true));
        Assert.Equal(PortalWindowProbe.Verdict.NotPumping, verdict.State);
        Assert.Contains("not responding", verdict.Detail);
    }

    [Fact]
    public void Memory_Pressure_At_The_Threshold()
    {
        var verdict = PortalWindowProbe.Classify(Facts(workingSet: PortalWindowProbe.MemoryPressureBytes));
        Assert.Equal(PortalWindowProbe.Verdict.MemoryPressure, verdict.State);
    }

    [Fact]
    public void Below_The_Threshold_Is_Healthy()
    {
        var verdict = PortalWindowProbe.Classify(Facts(workingSet: PortalWindowProbe.MemoryPressureBytes - 1));
        Assert.Equal(PortalWindowProbe.Verdict.Healthy, verdict.State);
    }

    [Fact]
    public void No_Main_Window_Is_Unknown_Never_Blocked()
    {
        var verdict = PortalWindowProbe.Classify(Facts(hasMain: false, workingSet: 12_000_000_000));
        Assert.Equal(PortalWindowProbe.Verdict.Unknown, verdict.State);
        Assert.Contains("cannot judge", verdict.Detail);
    }

    [Fact]
    public void Healthy_With_Popups_Notes_Them()
    {
        var verdict = PortalWindowProbe.Classify(Facts(popups: 2));
        Assert.Equal(PortalWindowProbe.Verdict.Healthy, verdict.State);
        Assert.Contains("2 owned popup(s)", verdict.Detail);
    }

    [Fact]
    public void MajorOf_Parses_Versions_From_Paths()
    {
        Assert.Equal(18, PortalWindowProbe.MajorOf(@"C:\Program Files\Siemens\Automation\Portal V18\Bin\Siemens.Automation.Portal.exe"));
        Assert.Equal(16, PortalWindowProbe.MajorOf(@"C:\Temp\Portal V16.0.1\Bin\Siemens.Automation.Portal.exe"));
        Assert.Equal(0, PortalWindowProbe.MajorOf(null));
        Assert.Equal(0, PortalWindowProbe.MajorOf("not a portal path"));
    }

    [Fact]
    public void BusyMessage_Names_Method_Queue_And_Window()
    {
        var modal = PortalWindowProbe.Classify(Facts(enabled: false));
        var text = OpennessWorkerClient.BusyMessage(18, ("update_block_logic", 2, 45.2), modal);
        Assert.Contains("busy with update_block_logic", text);
        Assert.Contains("(45 s in flight, 2 call(s) still waiting)", text);
        Assert.Contains("not sent and nothing was killed", text);
        Assert.Contains("The TIA Portal window shows:", text);
        Assert.Contains("modal dialog", text);
    }

    [Fact]
    public void BusyMessage_Without_Window_Stays_Quiet_About_Windows()
    {
        var text = OpennessWorkerClient.BusyMessage(16, (null, 0, 12.4), null);
        Assert.Contains("busy with another call", text);
        Assert.DoesNotContain("TIA window", text);
    }

    private static PortalWindowProbe.PortalWindowReading Reading(bool blocked, int version = 18) =>
        blocked
            ? new PortalWindowProbe.PortalWindowReading(Facts(enabled: false, version: version), PortalWindowProbe.Classify(Facts(enabled: false, version: version)))
            : new PortalWindowProbe.PortalWindowReading(Facts(version: version), PortalWindowProbe.Classify(Facts(version: version)));

    [Fact]
    public void WindowCheck_No_TIA_Is_Info()
    {
        var check = new TiaPortalWindowCheck(() => Array.Empty<PortalWindowProbe.PortalWindowReading>());
        var result = check.Run();
        Assert.Equal(DiagnosticStatus.Info, result.Status);
        Assert.Equal("tia-windows", result.Id);
    }

    [Fact]
    public void WindowCheck_Blocked_TIA_Is_Warn()
    {
        var check = new TiaPortalWindowCheck(() => new[] { Reading(blocked: true) });
        var result = check.Run();
        Assert.Equal(DiagnosticStatus.Warn, result.Status);
        Assert.Contains("blocked", result.Summary);
        Assert.Contains("V18", string.Join("\n", result.Evidence));
    }

    [Fact]
    public void WindowCheck_Healthy_Is_Ok()
    {
        var check = new TiaPortalWindowCheck(() => new[] { Reading(blocked: false) });
        var result = check.Run();
        Assert.Equal(DiagnosticStatus.Ok, result.Status);
        Assert.Contains("healthy", result.Summary);
    }
}
