using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SuperTia.Contracts;
using SuperTia.McpServer.Safety;
using SuperTia.McpServer.Tools;
using SuperTia.McpServer.Worker;

namespace SuperTia.McpServer
{
    internal static class Program
    {
        private static async Task Main(string[] args)
        {
            // `doctor` / `--doctor`: self-diagnosis CLI (host-side only, no TIA interaction) —
            // prints the report and exits 0, or 1 when any check failed.
            if (args.Any(a => a is "doctor" or "--doctor"))
            {
                var report = SuperTia.McpServer.Diagnostics.DoctorFactory.CreateDefault().Run();
                Console.Out.WriteLine(SuperTia.McpServer.Diagnostics.DoctorTextRenderer.Render(report));
                Environment.ExitCode = report.Status == SuperTia.McpServer.Diagnostics.DiagnosticStatus.Fail ? 1 : 0;
                return;
            }

            // `approve` / `--approve`: puts the worker starter into TIA Portal's allow list (asks for administrator
            // rights); `--dry-run` only tells what would change. Prints the report and exits 0, or 1 when it did not work.
            if (args.Any(a => a is "approve" or "--approve"))
            {
                Environment.ExitCode = await SuperTia.McpServer.Trust.ApproveCommand.Run(args, Console.Out);
                return;
            }

            // `merge <command> [options]`: TiaMerge's command line, run by the worker of the TIA version that has the
            // project open (list, init, snapshot, diff, plan, sync, rollback; `merge action <name>` for any action).
            // Prints what the command prints, line by line, and exits with TiaMerge's code (0 to 4).
            if (args.Length > 0 && string.Equals(args[0], "merge", StringComparison.OrdinalIgnoreCase))
            {
                using var services = new ServiceCollection()
                    .AddSingleton(new ProjectSessionBinding(null))
                    .AddSingleton(WriteSafetyService.Shared)
                    .AddSingleton<OpennessWorkerClient>()
                    .BuildServiceProvider();
                Environment.ExitCode = await Merge.MergeHost.RunAsync(args.Skip(1).ToArray(), services.GetRequiredService<OpennessWorkerClient>(), Console.Out, Console.Error);
                return;
            }

            var builder = Host.CreateApplicationBuilder(args);
            builder.Logging.AddConsole(opts => opts.LogToStandardErrorThreshold = LogLevel.Trace);
            builder.Services.AddSingleton(new ProjectSessionBinding(ResolveStartupProjectPath(args)));
            builder.Services.AddSingleton(WriteSafetyService.Shared);
            builder.Services.AddSingleton<OpennessWorkerClient>();
            builder.Services.AddMcpServer(options =>
            {
                // Server name and title sent to the MCP client on `initialize`. (The SDK default
                // would be the entry assembly name, "SuperTia.McpServer".)
                options.ServerInfo = new Implementation
                {
                    Name = "SuperTia",
                    Title = "Super Tia",
                    Version = "1.0.0"
                };
            }).WithStdioServerTransport().WithToolsFromAssembly();
            var app = builder.Build();
            // The warm-up scans every running, already-trusting version at start so the first real
            // request often finds results fresh. One-shot probes (and any embedder that must not
            // put six attaches on TIA at once) skip it with SUPERTIA_NO_WARMUP=1.
            if (Environment.GetEnvironmentVariable("SUPERTIA_NO_WARMUP") != "1")
            {
                StartWarmUp(app.Services.GetRequiredService<OpennessWorkerClient>());
            }
            await app.RunAsync();
        }

        /// <summary>
        /// Attaches the read sessions of every running, trusting TIA Portal version in the background while
        /// the server starts serving: a version whose session is already warm answers its first picker scan
        /// and its first agent read in milliseconds instead of the ~10-35 s Openness attach. Runs once per
        /// server process, fire-and-forget, never blocks or fails a tool call, and never asks the trust
        /// question: a version that does not already trust Super Tia (or whose trust is unknown) is skipped,
        /// so TIA Portal is never prompted.
        /// </summary>
        private static void StartWarmUp(OpennessWorkerClient client)
        {
            _ = Task.Run(async () =>
            {
                foreach (var version in PortalProcesses.RunningMajors())
                {
                    var trust = OpennessWorkerClient.TrustOf(version);
                    _ = Task.Run(async () =>
                    {
                        if (trust != SuperTia.McpServer.Trust.TrustState.Trusted) return;
                        try
                        {
                            Console.Error.WriteLine($"[WARMUP] V{version}: scanning in the background so the session stays attached");
                            await client.ScanProjectAsync(version, TimeSpan.FromSeconds(180), askTrust: false).ConfigureAwait(false);
                        }
                        catch
                        {
                            // The warm-up never fails a tool call and never fails the server.
                        }
                    });
                }
            });
        }

        private static string? ResolveStartupProjectPath(string[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                if (string.Equals(args[i], "--project", StringComparison.OrdinalIgnoreCase) &&
                    i + 1 < args.Length)
                {
                    return args[i + 1];
                }

                const string projectPrefix = "--project=";
                if (args[i].StartsWith(projectPrefix, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i].Substring(projectPrefix.Length);
                }
            }

            return Environment.GetEnvironmentVariable("TIA_MCP_PROJECT_PATH");
        }
    }
}
