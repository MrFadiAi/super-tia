using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace SuperTia.McpServer.Tools;

/// <summary>
/// Non-blocking Win32 look at the windows of the running TIA Portal processes: a modal dialog
/// (for example the 10 GB memory-limit box) disables the main window while it waits, a UI thread
/// that stopped pumping shows as a hung window, and a huge working set hints at memory pressure.
/// Read-only queries of the TIA processes — never an Openness attach, never a wait on TIA.
/// </summary>
public static class PortalWindowProbe
{
    /// <summary>Working set at or above this counts as memory pressure (default 10 GB).</summary>
    public const long MemoryPressureBytes = 10L << 30;

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(System.IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int processId);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    private const int GWL_STYLE = -16;
    private const int WS_DISABLED = 0x08000000;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc enumProc, IntPtr lParam);

    /// <summary>One process's facts plus what they mean.</summary>
    public sealed record PortalWindowReading(WindowFacts Facts, Verdict Verdict);

    /// <summary>The raw, non-blocking facts about one TIA Portal process's windows.</summary>
    public sealed record WindowFacts(
        int ProcessId,
        bool HasMainWindow,
        bool MainWindowEnabled,
        bool MainWindowHung,
        bool MainWindowVisible,
        int EnabledOwnedPopups,
        long WorkingSet64,
        int MajorVersion,
        string ExecutablePath);

    /// <summary>What the facts mean; Detail names it the way a person would read it.</summary>
    public sealed record Verdict(string State, string Detail)
    {
        public const string Healthy = "healthy";
        public const string Modal = "modal";
        public const string NotPumping = "not-pumping";
        public const string MemoryPressure = "memory-pressure";
        public const string Unknown = "unknown";
    }

    /// <summary>Pure: what the window facts of one TIA process mean. "No main window" is Unknown
    /// (another session or a tray-only process) — never "blocked". Order: modal beats not-pumping
    /// beats memory pressure; popups only decorate a verdict that the main window already earned.</summary>
    public static Verdict Classify(WindowFacts facts, long memoryPressureBytes = MemoryPressureBytes)
    {
        if (!facts.HasMainWindow)
        {
            return new Verdict(Verdict.Unknown, "main window handle unavailable (other session or tray) — cannot judge");
        }

        if (!facts.MainWindowEnabled)
        {
            var popups = facts.EnabledOwnedPopups > 0 ? $" ({facts.EnabledOwnedPopups} dialog window(s) open)" : string.Empty;
            return new Verdict(Verdict.Modal, $"the main window is disabled — a modal dialog is up{popups}; answer or close it, or restart TIA Portal");
        }

        if (facts.MainWindowHung)
        {
            return new Verdict(Verdict.NotPumping, "the main window is not responding (UI thread not pumping)");
        }

        if (facts.WorkingSet64 >= memoryPressureBytes)
        {
            return new Verdict(
                Verdict.MemoryPressure,
                $"working set {facts.WorkingSet64 / (double)(1L << 30):F1} GB is at or above the {memoryPressureBytes / (double)(1L << 30):F0} GB pressure threshold — TIA may show or soon show its memory-limit dialog");
        }

        var note = facts.EnabledOwnedPopups > 0
            ? $" (healthy; {facts.EnabledOwnedPopups} owned popup(s) open)"
            : " (healthy)";
        return new Verdict(Verdict.Healthy, $"the main window is enabled and responding{note}");
    }

    /// <summary>Probes every running TIA Portal process. Never waits on TIA and never attaches:
    /// process + window queries only. Versions come from the executable path.</summary>
    public static IReadOnlyList<PortalWindowReading> ProbeRunningPortals(long memoryPressureBytes = MemoryPressureBytes)
    {
        var results = new List<PortalWindowReading>();
        var processes = SafeGetPortalProcesses();
        foreach (var entry in processes)
        {
            try
            {
                var facts = Collect(entry.Process, entry.MajorVersion);
                results.Add(new PortalWindowReading(facts, Classify(facts, memoryPressureBytes)));
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // A process that vanishes or denies access mid-probe reads as unknown, not blocked.
                var unknown = new WindowFacts(entry.ProcessId, HasMainWindow: false, MainWindowEnabled: true, MainWindowHung: false,
                    MainWindowVisible: false, EnabledOwnedPopups: 0, WorkingSet64: 0, entry.MajorVersion, entry.Path ?? "");
                results.Add(new PortalWindowReading(unknown, Classify(unknown, memoryPressureBytes)));
            }
            finally
            {
                try { entry.Process.Dispose(); } catch { /* already gone */ }
            }
        }

        return results;
    }

    /// <summary>The version + verdict of the TIA Portal that runs now for a major version, or null
    /// when that version does not run. Feeds the busy-timeout error path.</summary>
    public static Verdict? VerdictForVersion(int majorVersion, long memoryPressureBytes = MemoryPressureBytes)
        => ProbeRunningPortals(memoryPressureBytes)
            .Where(reading => reading.Facts.MajorVersion == majorVersion)
            .Select(reading => (Verdict?)reading.Verdict)
            .FirstOrDefault();

    /// <summary>Pure: collect the window facts of one process (public for tests on Windows).</summary>
    public static WindowFacts Collect(Process process, int majorVersion)
    {
        var handle = TryGetMainWindow(process);
        var enabled = true;
        var hung = false;
        var visible = false;
        var popups = 0;
        if (handle != IntPtr.Zero)
        {
            enabled = IsWindowEnabled(handle);
            hung = IsHungAppWindow(handle);
            visible = IsWindowVisible(handle);
            popups = CountEnabledOwnedPopups(handle, ProcessIdOf(process));
        }

        return new WindowFacts(
            ProcessIdOf(process),
            HasMainWindow: handle != IntPtr.Zero,
            MainWindowEnabled: enabled,
            MainWindowHung: hung,
            MainWindowVisible: visible,
            EnabledOwnedPopups: popups,
            WorkingSet64: TryWorkingSet(process),
            MajorVersion: majorVersion,
            ExecutablePath: TryMainModule(process) ?? "");
    }

    private static IntPtr TryGetMainWindow(Process process)
    {
        try { return process.MainWindowHandle; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return IntPtr.Zero; }
    }

    private static int ProcessIdOf(Process process)
    {
        try { return process.Id; }
        catch { return 0; }
    }

    private static long TryWorkingSet(Process process)
    {
        try { return process.WorkingSet64; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return 0; }
    }

    private static string? TryMainModule(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
    }

    private static List<(Process Process, int MajorVersion, int ProcessId, string? Path)> SafeGetPortalProcesses()
    {
        var list = new List<(Process Process, int MajorVersion, int ProcessId, string? Path)>();
        try
        {
            foreach (var process in Process.GetProcessesByName("Siemens.Automation.Portal"))
            {
                var path = TryMainModule(process);
                var version = MajorOf(path);
                if (version > 0) list.Add((process, version, ProcessIdOf(process), path));
                else process.Dispose();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return list;
        }

        return list
            .GroupBy(p => p.Item2)
            .Select(group => group.OrderBy(p => p.ProcessId).First())
            .ToList();
    }

    /// <summary>Pure: the TIA Portal major version from a path such as "...Portal V18\Bin\...".</summary>
    internal static int MajorOf(string? path) =>
        path is null
            ? 0
            : int.TryParse(
                Regex.Match(path, @"\\Portal V(\d+)", RegexOptions.IgnoreCase).Groups[1].Value,
                out var major) ? major : 0;

    /// <summary>Top-level windows owned by <paramref name="ownerHandle"/> that are visible and
    /// enabled — the windows a person would have to answer. Non-blocking.</summary>
    private static int CountEnabledOwnedPopups(IntPtr ownerHandle, int ownerProcessId)
    {
        int count = 0;
        EnumWindows((hWnd, lParam) =>
        {
            int owner = GetWindowLong(hWnd, 4 /* GW_OWNER */);
            if (owner == 0) return true;
            GetWindowThreadProcessId(hWnd, out var pid);
            if (pid != ownerProcessId) return true;
            if (!IsWindowVisible(hWnd)) return true;
            if (IsWindowEnabled(hWnd)) count++;
            return true;
        }, IntPtr.Zero);
        return count;
    }
}
