using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;

namespace SuperTia.Worker
{
    /// <summary>
    /// Stable starter of the TIA Portal Openness worker. TIA Portal approves ONE exact exe file
    /// (path + modification date + SHA-256) for "Business access" (Openness) and asks again for every
    /// changed file, so the exe that attaches to TIA Portal must never change between Super Tia
    /// releases. This program therefore contains no TIA code at all:
    /// <list type="number">
    /// <item>decide the TIA major version: <c>--tia-version &lt;n&gt;</c>, else the
    /// <c>TIA_PREFERRED_VERSION</c> environment variable (set by the host), else auto-detect (the
    /// newest installed version that has an assembly folder next to the starter);</item>
    /// <item>point an <see cref="AppDomain.AssemblyResolve"/> handler at that version's Openness
    /// folder (<see cref="TiaInstallation"/>);</item>
    /// <item>load <c>v&lt;nn&gt;\SuperTia.Openness.dll</c> from the starter's own folder, or from the
    /// folder the host names in <see cref="WorkerHomeVariable"/> (Super Tia keeps the starter at a
    /// path that stays, two folders above the build the host runs from), and run its
    /// <c>Program.Main(string[] args)</c>, exiting with its exit code.</item>
    /// </list>
    /// The worker protocol (newline-delimited JSON on stdin/stdout, UTF-8) is untouched: it lives in
    /// the version assembly. Keep this file free of references to anything but the framework.
    /// </summary>
    internal static class Program
    {
        /// <summary>Assembly name every version build produces (in its own v&lt;nn&gt; folder).</summary>
        internal const string OpennessAssemblyName = "SuperTia.Openness";

        /// <summary>Entry point inside the version assembly (its public static Main).</summary>
        internal const string EntryPointTypeName = "SuperTia.Openness.Program";

        /// <summary>Environment variable the host sets for an explicit version (also read by the
        /// version assembly's own resolver).</summary>
        internal const string PreferredVersionVariable = "TIA_PREFERRED_VERSION";

        /// <summary>Environment variable by which the host names the folder that holds the version
        /// assemblies when they do not lie next to the starter (TIA Portal trusts this file by its path,
        /// so Super Tia keeps it where it is while the builds under it change).</summary>
        internal const string WorkerHomeVariable = "SUPERTIA_WORKER_HOME";

        /// <summary>Default assembly folder when nothing is installed at all: the V21 assembly
        /// starts without TIA Portal (and reports "no installation detected") exactly as the
        /// former always-packaged V21 worker did.</summary>
        internal const string DefaultVersionFolder = "v21";

        private static int Main(string[] args)
        {
            try
            {
                return Run(args, VersionHome(AppDomain.CurrentDomain.BaseDirectory, Environment.GetEnvironmentVariable(WorkerHomeVariable)));
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[SuperTia.Worker] " + Describe(ex));
                return 1;
            }
        }

        /// <summary>The folder of the version assemblies: the one the host named, else the starter's own.</summary>
        internal static string VersionHome(string starterDirectory, string? named)
        {
            var text = named?.Trim();
            return string.IsNullOrEmpty(text) ? starterDirectory : Path.GetFullPath(text);
        }

        internal static int Run(string[] args, string baseDirectory)
        {
            var requested = ParseTiaVersionArgument(args, out var forwardedArgs);
            if (!requested.HasValue)
            {
                requested = ParseTiaVersion(Environment.GetEnvironmentVariable(PreferredVersionVariable));
            }

            int major;
            if (requested.HasValue)
            {
                major = requested.Value;
            }
            else
            {
                major = AutoDetect(baseDirectory)
                    ?? throw new InvalidOperationException(
                        "No TIA Portal installation was found and no version assembly (" + DefaultVersionFolder +
                        "\\" + OpennessAssemblyName + ".dll) is available next to SuperTia.Worker.exe.");
            }

            var folder = TiaInstallation.VersionFolderFor(major);
            var versionFolder = Path.Combine(baseDirectory, folder);
            var assemblyPath = Path.Combine(versionFolder, OpennessAssemblyName + ".dll");
            if (!File.Exists(assemblyPath))
            {
                throw new FileNotFoundException(
                    $"The {folder}\\{OpennessAssemblyName}.dll assembly for TIA Portal V{major} was not found next to SuperTia.Worker.exe ({assemblyPath}).",
                    assemblyPath);
            }

            // The version assembly's own detector reads TIA_PREFERRED_VERSION; hand it the version
            // that is actually being loaded so get_tia_version and the version-specific hints agree
            // with the assembly in use (also when the version came from --tia-version or the fallback).
            Environment.SetEnvironmentVariable(PreferredVersionVariable, major.ToString(CultureInfo.InvariantCulture));

            var dllDirectory = TiaInstallation.FindOpennessDirectory(major);

            // The version assembly runs in an application domain of its own, with the version folder as its
            // base: every assembly it needs is looked up there first. The starter lies in the folder of Super
            // Tia's host, a .NET 8 program with libraries of the same names (System.Text.Json and others for
            // .NET 8): found first in the starter's own folder, they do not run on .NET Framework.
            var domain = AppDomain.CreateDomain("SuperTia worker V" + major, null, new AppDomainSetup
            {
                ApplicationBase = versionFolder,
                ConfigurationFile = AppDomain.CurrentDomain.SetupInformation.ConfigurationFile
            });
            // In that domain too the starter's resolver answers first for Siemens.Engineering* (the call runs there).
            var start = (WorkerDomain)domain.CreateInstanceFromAndUnwrap(Assembly.GetExecutingAssembly().Location, typeof(WorkerDomain).FullName!);
            start.Prepare(major, dllDirectory);

            Console.Error.WriteLine(
                $"[SuperTia.Worker] TIA Portal V{major}: running {folder}\\{OpennessAssemblyName}.dll ({AssemblyName.GetAssemblyName(assemblyPath).Version})");

            // The entry point of the version assembly is its public static Main(string[] args); its exit code is
            // this process's. The domain stays for the life of the process: the worker's threads and TIA Portal
            // objects live in it.
            return start.Run(assemblyPath, EntryPointTypeName, forwardedArgs);
        }

        /// <summary>Extracts <c>--tia-version &lt;n&gt;</c> (or <c>--tia-version=&lt;n&gt;</c>) from
        /// the command line; <paramref name="forwardedArgs"/> receives everything else. Null when the
        /// option is absent; a non-numeric value throws.</summary>
        internal static int? ParseTiaVersionArgument(string[] args, out string[] forwardedArgs)
        {
            var rest = new List<string>(args.Length);
            int? version = null;
            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (string.Equals(arg, "--tia-version", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= args.Length)
                    {
                        throw new ArgumentException("--tia-version requires a value, e.g. --tia-version 18.");
                    }

                    version = ParseTiaVersionText(args[++i], "--tia-version");
                    continue;
                }

                if (arg.StartsWith("--tia-version=", StringComparison.OrdinalIgnoreCase))
                {
                    version = ParseTiaVersionText(arg.Substring("--tia-version=".Length), "--tia-version");
                    continue;
                }

                rest.Add(arg);
            }

            forwardedArgs = rest.ToArray();
            return version;
        }

        /// <summary>A bare integer, or null when the text is empty or not a number (the version
        /// assembly's resolver ignores unparsable values the same way).</summary>
        internal static int? ParseTiaVersion(string? text)
            => int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

        private static int ParseTiaVersionText(string text, string option)
            => int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : throw new ArgumentException($"'{text}' is not a TIA Portal major version ({option} <n>, e.g. {option} 18).");

        /// <summary>Newest installed version (probe order 21, 19, 18, 16) that also has its version
        /// assembly folder next to the starter. Falls back to <see cref="DefaultVersionFolder"/> when
        /// no TIA Portal is installed at all, so the assembly can still answer version queries.</summary>
        internal static int? AutoDetect(string baseDirectory)
        {
            foreach (var candidate in TiaInstallation.ProbeOrder)
            {
                if (HasVersionAssembly(baseDirectory, candidate) && TiaInstallation.FindOpennessDirectory(candidate) is not null)
                {
                    return candidate;
                }
            }

            return HasVersionAssembly(baseDirectory, 21) ? 21 : null;
        }

        private static bool HasVersionAssembly(string baseDirectory, int tiaMajorVersion)
            => File.Exists(Path.Combine(baseDirectory, TiaInstallation.VersionFolderFor(tiaMajorVersion), OpennessAssemblyName + ".dll"));

        private static string Describe(Exception ex)
            => ex is TargetInvocationException { InnerException: not null } inner ? inner.InnerException!.GetType().Name + ": " + inner.InnerException.Message
                : ex.GetType().Name + ": " + ex.Message;
    }

    /// <summary>
    /// The starter's part in the worker's application domain: an object that lives in that domain, so that a
    /// call on it registers the resolver for Siemens.Engineering* there. Created by
    /// <see cref="AppDomain.CreateInstanceFromAndUnwrap(string, string)"/> from the starter's own file.
    /// </summary>
    public sealed class WorkerDomain : MarshalByRefObject
    {
        /// <summary>The object lives as long as the domain: the worker runs for hours.</summary>
        public override object InitializeLifetimeService() => null!;

        /// <summary>Registers the resolver of the starter in this domain and reports where the Openness
        /// assemblies came from (assembly loads only; TIA Portal is not contacted).</summary>
        public void Prepare(int tiaMajorVersion, string? dllDirectory)
        {
            OpennessAssemblyResolver.Register(tiaMajorVersion, dllDirectory);
            OpennessAssemblyResolver.Probe(tiaMajorVersion, dllDirectory);
        }

        /// <summary>Loads the version assembly in this domain and runs its entry point; the call lasts as long
        /// as the worker runs, and its exception and exit code come back to the starter.</summary>
        public int Run(string assemblyPath, string entryTypeName, string[] args)
        {
            var openness = Assembly.LoadFrom(assemblyPath);
            var entry = openness.GetType(entryTypeName, throwOnError: false)
                ?.GetMethod("Main", BindingFlags.Public | BindingFlags.Static);
            if (entry is null)
            {
                throw new MissingMethodException($"The version assembly {assemblyPath} has no public static Main(string[] args).");
            }

            var result = entry.Invoke(null, new object[] { args });
            return result is int exitCode ? exitCode : 0;
        }
    }
}
