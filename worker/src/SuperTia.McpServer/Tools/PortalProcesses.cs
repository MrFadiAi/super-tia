using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SuperTia.McpServer.Tools;

/// <summary>
/// Which TIA Portal versions run right now, read from the running processes: the scan needs no worker process and no
/// Openness attach for that. A version without a running TIA Portal has no project to scan.
/// </summary>
internal static class PortalProcesses
{
    /// <summary>The majors of the TIA Portal versions that run now (16 for ...\Portal V16\...), in order.</summary>
    public static IReadOnlyList<int> RunningMajors() => Majors(Executables());

    /// <summary>Pure: the majors in paths such as "...\Portal V18\Bin\Siemens.Automation.Portal.exe", deduped and in order.</summary>
    internal static IReadOnlyList<int> Majors(IEnumerable<string> executables) =>
        executables.Select(path => Regex.Match(path, @"\\Portal V(\d+(?:\.\d+)?)\\", RegexOptions.IgnoreCase))
            .Where(match => match.Success)
            .Select(match => int.Parse(match.Groups[1].Value.Split('.')[0], CultureInfo.InvariantCulture))
            .Distinct()
            .Order()
            .ToList();

    private static IEnumerable<string> Executables()
    {
        try
        {
            return Process.GetProcessesByName("Siemens.Automation.Portal")
                .Select(process =>
                {
                    try { return process.MainModule?.FileName; }
                    catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
                    finally { process.Dispose(); }
                })
                .Where(name => name is not null)
                .Select(name => name!)
                .ToList();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return [];
        }
    }
}
