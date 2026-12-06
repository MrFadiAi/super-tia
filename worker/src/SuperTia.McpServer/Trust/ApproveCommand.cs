using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using SuperTia.Contracts;
using SuperTia.McpServer.Diagnostics;
using SuperTia.McpServer.Diagnostics.Checks;

namespace SuperTia.McpServer.Trust;

/// <summary>
/// <c>SuperTia.McpServer approve</c>: the worker starter is put into TIA Portal's allow list for every installed
/// version (<see cref="Approval"/>). The list is the machine's, so writing it needs administrator rights: started
/// without them, the program asks Windows for them (the UAC question) and runs itself again elevated. The elevated
/// run reports through a file, because its output cannot be piped.
/// </summary>
internal static class ApproveCommand
{
    /// <summary>Exit code when the starter is trusted by every installed TIA Portal version.</summary>
    public const int Ok = 0;

    public const int Failed = 1;

    public static async Task<int> Run(string[] args, TextWriter output)
    {
        var dryRun = args.Any(a => a is "--dry-run" or "-n");
        var elevated = args.Contains("--elevated");
        var resultFile = args.SkipWhile(a => a != "--result").Skip(1).FirstOrDefault();
        // The list is the machine's: without administrator rights nothing can be written, so they are asked for first
        // and the report comes from the elevated run alone.
        if (!elevated && !dryRun && !IsAdministrator()) return await Elevate(dryRun, output).ConfigureAwait(false);

        var text = new StringWriter();
        var code = Write(new WindowsAllowList(), new RealFileSystemProbe(), StarterPath(), dryRun, text).ExitCode;
        var report = text.ToString();
        await output.WriteAsync(report).ConfigureAwait(false);
        if (resultFile != null)
        {
            try { await File.WriteAllTextAsync(resultFile, report).ConfigureAwait(false); }
            catch (IOException) { /* The caller then reports that the elevated run said nothing. */ }
            catch (UnauthorizedAccessException) { }
        }

        return code;
    }

    private const string NotAdministrator = "Administrator rights are needed";

    /// <summary>How <c>approve</c> ended: its exit code, and what became of the allow list when it got that far.</summary>
    internal sealed record Report(int ExitCode, ApprovalOutcome? Outcome);

    /// <summary>The whole command without the elevation; also what the elevated run does.</summary>
    internal static Report Write(IAllowList list, IFileSystemProbe files, string starterPath, bool dryRun, TextWriter output)
    {
        output.WriteLine("=== Approve in TIA Portal ===");
        output.WriteLine("Worker starter: " + starterPath);
        if (!files.FileExists(starterPath))
        {
            output.WriteLine("The worker starter was not found. Super Tia is not completely installed: reinstall it.");
            return new Report(Failed, null);
        }

        var hash = files.ComputeSha256Base64(starterPath);
        var written = files.GetLastWriteTimeUtc(starterPath);
        if (hash == null || written == null)
        {
            output.WriteLine("The worker starter could not be read. Close Super Tia, then try again.");
            return new Report(Failed, null);
        }

        output.WriteLine("SHA-256: " + hash);
        var versions = list.Versions();
        if (versions.Count == 0)
        {
            output.WriteLine("No TIA Portal was found on this computer (no Openness entry in the registry). Install TIA Portal first.");
            return new Report(Failed, null);
        }

        output.WriteLine("TIA Portal versions found: " + string.Join(", ", versions));
        if (dryRun) output.WriteLine("Dry run: nothing is written to the allow list.");
        ApprovalOutcome outcome;
        try
        {
            outcome = Approval.Apply(list, starterPath, hash, written.Value.UtcDateTime, dryRun, output);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            output.WriteLine(NotAdministrator + " to change the allow list of TIA Portal. (" + ex.Message + ")");
            return new Report(Failed, null);
        }
        catch (IOException ex)
        {
            output.WriteLine(ex.Message);
            return new Report(Failed, null);
        }

        output.WriteLine();
        output.WriteLine(dryRun
            ? $"{outcome.Added} would be approved, {outcome.Refreshed} refreshed, {outcome.Current} already approved."
            : outcome.Added + outcome.Refreshed == 0
                ? "Nothing to do: every TIA Portal version trusts the worker already."
                : $"Done: {outcome.Added} approved, {outcome.Refreshed} refreshed, {outcome.Current} were approved already. TIA Portal attaches to Super Tia's worker without asking.");
        return new Report(Ok, outcome);
    }

    /// <summary>The starter the host starts, and so the file TIA Portal has to trust: beside the host, else
    /// two folders above it (see <see cref="WorkerLayout"/>).</summary>
    internal static string StarterPath() =>
        WorkerLayout.FindStarter(AppContext.BaseDirectory, File.Exists) ?? Path.Combine(AppContext.BaseDirectory, WorkerBinariesCheck.StarterExeName);

    /// <summary>Whether this process may change the machine's registry.</summary>
    internal static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException || ex is UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Runs the command again with administrator rights and shows what the elevated run reported.</summary>
    private static async Task<int> Elevate(bool dryRun, TextWriter output)
    {
        var result = Path.Combine(Path.GetTempPath(), "SuperTia-approve-" + Guid.NewGuid().ToString("N") + ".txt");
        var start = new ProcessStartInfo(Environment.ProcessPath ?? ApproveCommandPath())
        {
            Arguments = "approve --elevated" + (dryRun ? " --dry-run" : "") + " --result \"" + result + "\"",
            UseShellExecute = true,
            Verb = "runAs",
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        output.WriteLine("Windows asks for administrator rights ...");
        Process? process;
        try
        {
            process = Process.Start(start);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            output.WriteLine("Administrator rights were not given. Nothing was written.");
            return Failed;
        }

        using var run = process;
        await run!.WaitForExitAsync().ConfigureAwait(false);
        var exitCode = run.ExitCode;

        string report;
        try { report = File.Exists(result) ? await File.ReadAllTextAsync(result).ConfigureAwait(false) : ""; }
        catch (IOException) { report = ""; }
        catch (UnauthorizedAccessException) { report = ""; }
        if (report.Length > 0) await output.WriteAsync(report).ConfigureAwait(false);
        return report.Length > 0 ? exitCode : Failed;
    }

    private static string ApproveCommandPath()
    {
        // The host is its own executable: the main module, or what started the process.
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.MainModule?.FileName ?? Environment.GetCommandLineArgs()[0];
        }
        catch (Win32Exception)
        {
            return Environment.GetCommandLineArgs()[0];
        }
    }
}
