using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace SuperTia.Worker
{
    /// <summary>
    /// Finds the Openness (Siemens.Engineering*) DLL folder of an installed TIA Portal version and
    /// resolves <c>Siemens.Engineering*</c> assembly requests from it. Adapted from the worker's
    /// own <c>AssemblyResolver</c> / <c>TiaVersionDetector</c>, without any Siemens reference:
    /// discovery chain per version (newest first): environment variable <c>TiaPortalV&lt;nn&gt;Dir</c>,
    /// registry <c>HKLM\SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V&lt;nn&gt;</c>
    /// (<c>INSTALLPATH</c>), registry <c>HKLM\SOFTWARE\Siemens\Automation\_InstalledSoftware\TIAP\&lt;nn&gt;.0</c>
    /// (<c>Path</c>), then the default folder <c>C:\Program Files\Siemens\Automation\Portal V&lt;nn&gt;</c>.
    /// Under the install root the DLLs live in <c>PublicAPI\V&lt;nn&gt;\net48</c> (V21+) or
    /// <c>PublicAPI\V&lt;nn&gt;</c> (V16-V20).
    /// </summary>
    internal static class TiaInstallation
    {
        /// <summary>Probe order of the worker's <c>TiaVersionDetector</c>: newest first.</summary>
        internal static readonly int[] ProbeOrder = { 21, 19, 18, 16 };

        /// <summary>Version folder (next to the starter) that carries the assembly for a TIA major
        /// version. Same routing as the host's <c>OpennessWorkerClient.WorkerIdentityForVersion</c>:
        /// V16 -> v16, V17-V20 -> v18 (unverified on real TIA), V21+ -> v21.</summary>
        internal static string VersionFolderFor(int tiaMajorVersion)
        {
            if (tiaMajorVersion == 16)
            {
                return "v16";
            }

            return tiaMajorVersion >= 17 && tiaMajorVersion < 21 ? "v18" : "v21";
        }

        /// <summary>Openness DLL folder of <paramref name="tiaMajorVersion"/>, or null when that
        /// version is not installed (nothing in the chain leads to a folder with the DLLs).</summary>
        internal static string? FindOpennessDirectory(int tiaMajorVersion)
        {
            // 1. Environment variable TiaPortalV<nn>Dir (install root or the DLL folder itself).
            var envPath = Environment.GetEnvironmentVariable("TiaPortalV" + tiaMajorVersion + "Dir");
            if (!string.IsNullOrWhiteSpace(envPath))
            {
                var candidate = ResolveDllDirectory(envPath.Trim().Trim('"'), tiaMajorVersion);
                if (candidate is not null && Directory.Exists(candidate))
                {
                    return candidate;
                }
            }

            // 2. + 3. Registry (both known Siemens layouts, 64-bit view first, then 32-bit).
            var fromRegistry = ProbeRegistry(tiaMajorVersion);
            if (fromRegistry is not null)
            {
                return fromRegistry;
            }

            // 4. Default install folder (same literal as the worker's TiaVersionDetector).
            var standard = ResolveDllDirectory(
                @"C:\Program Files\Siemens\Automation\Portal V" + tiaMajorVersion,
                tiaMajorVersion);
            if (standard is not null && Directory.Exists(standard))
            {
                return standard;
            }

            return null;
        }

        private static string? ProbeRegistry(int tiaMajorVersion)
        {
            var keys = new[]
            {
                (@"SOFTWARE\Siemens\Automation\InstalledApps\Totally Integrated Automation Portal V" + tiaMajorVersion, "INSTALLPATH"),
                (@"SOFTWARE\Siemens\Automation\_InstalledSoftware\TIAP\" + tiaMajorVersion + ".0", "Path")
            };

            foreach (var (subKey, valueName) in keys)
            {
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
                {
                    try
                    {
                        using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                        using var key = baseKey.OpenSubKey(subKey);
                        if (key is null)
                        {
                            continue;
                        }

                        var installPath = key.GetValue(valueName) as string;
                        if (string.IsNullOrWhiteSpace(installPath))
                        {
                            // Other common value names seen on Siemens installs.
                            installPath = key.GetValue("INSTALLPATH") as string
                                ?? key.GetValue("Path") as string
                                ?? key.GetValue(string.Empty) as string;
                        }

                        if (string.IsNullOrWhiteSpace(installPath))
                        {
                            continue;
                        }

                        var candidate = ResolveDllDirectory(installPath!, tiaMajorVersion);
                        if (candidate is not null && Directory.Exists(candidate))
                        {
                            return candidate;
                        }
                    }
                    catch (SystemException)
                    {
                        // Missing/unreadable key: try the next view; never crash the starter.
                    }
                }
            }

            return null;
        }

        /// <summary>Under an install root: <c>PublicAPI\V&lt;nn&gt;\net48</c> (V21+) or
        /// <c>PublicAPI\V&lt;nn&gt;</c>. A base path that already is the DLL folder (contains
        /// "PublicAPI" and the expected DLL) is accepted as is. Null when nothing fits.</summary>
        internal static string? ResolveDllDirectory(string basePath, int tiaMajorVersion)
        {
            var publicApi = Path.Combine(basePath, "PublicAPI", "V" + tiaMajorVersion);
            if (tiaMajorVersion >= 21)
            {
                var net48Path = Path.Combine(publicApi, "net48");
                if (Directory.Exists(net48Path))
                {
                    return net48Path;
                }

                if (Directory.Exists(publicApi))
                {
                    return publicApi;
                }
            }

            // V16-V20: PublicAPI/V<nn> (single Siemens.Engineering.dll)
            if (Directory.Exists(publicApi))
            {
                return publicApi;
            }

            // Maybe basePath itself is the DLL directory.
            if (basePath.IndexOf("PublicAPI", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                if (tiaMajorVersion >= 21)
                {
                    var net48Sub = Path.Combine(basePath, "net48");
                    if (Directory.Exists(net48Sub) && File.Exists(Path.Combine(net48Sub, "Siemens.Engineering.Base.dll")))
                    {
                        return net48Sub;
                    }
                }

                var expectedDll = tiaMajorVersion >= 21 ? "Siemens.Engineering.Base.dll" : "Siemens.Engineering.dll";
                if (File.Exists(Path.Combine(basePath, expectedDll)))
                {
                    return basePath;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// <see cref="AppDomain.AssemblyResolve"/> handler for <c>Siemens.Engineering*</c>: answers from
    /// the Openness folder of the TIA version the starter selected. V21+ loads the split DLLs by
    /// name; V16-V20 redirect only the main <c>Siemens.Engineering</c> assembly (sub-assemblies
    /// such as <c>Siemens.Engineering.Contract</c> come from the GAC — redirecting them to the single
    /// DLL fails because the manifests differ). Registered before the version assembly runs, so it
    /// answers first; the assembly's own resolver stays as a fallback.
    /// </summary>
    internal static class OpennessAssemblyResolver
    {
        private const string SiemensPrefix = "Siemens.Engineering";
        private static readonly object Gate = new();
        private static Assembly? _singleDllCache;

        public static void Register(int tiaMajorVersion, string? dllDirectory)
        {
            AppDomain.CurrentDomain.AssemblyResolve += (_, args) => Resolve(args.Name, tiaMajorVersion, dllDirectory);
        }

        internal static Assembly? Resolve(string? requestedName, int tiaMajorVersion, string? dllDirectory)
        {
            string? name;
            try
            {
                name = new AssemblyName(requestedName ?? string.Empty).Name;
            }
            catch (ArgumentException)
            {
                return null;
            }

            if (name is null || !name.StartsWith(SiemensPrefix, StringComparison.Ordinal) || dllDirectory is null)
            {
                return null;
            }

            if (tiaMajorVersion >= 21)
            {
                var splitPath = Path.Combine(dllDirectory, name + ".dll");
                return File.Exists(splitPath) ? Assembly.LoadFrom(splitPath) : null;
            }

            if (!string.Equals(name, "Siemens.Engineering", StringComparison.Ordinal))
            {
                return null; // GAC / default probing
            }

            lock (Gate)
            {
                if (_singleDllCache is not null)
                {
                    return _singleDllCache;
                }

                var singleDllPath = Path.Combine(dllDirectory, "Siemens.Engineering.dll");
                if (File.Exists(singleDllPath))
                {
                    _singleDllCache = Assembly.LoadFrom(singleDllPath);
                    return _singleDllCache;
                }
            }

            return null;
        }

        /// <summary>Main Openness assemblies of a version: the split pair for V21+, the single DLL
        /// for V16-V20.</summary>
        internal static IReadOnlyList<string> MainAssemblyNames(int tiaMajorVersion)
            => tiaMajorVersion >= 21
                ? new[] { "Siemens.Engineering.Base", "Siemens.Engineering.Step7" }
                : new[] { "Siemens.Engineering" };

        /// <summary>
        /// Loads the version's main Openness assemblies right away (no TIA Portal contact — just
        /// assembly loads) and reports where they came from on stderr, so a broken installation
        /// shows here with a precise message instead of at the first TIA call. Never fatal: on
        /// failure the version assembly starts anyway and fails at first use, exactly as before.
        /// </summary>
        public static void Probe(int tiaMajorVersion, string? dllDirectory)
        {
            if (dllDirectory is null)
            {
                Console.Error.WriteLine(
                    $"[SuperTia.Worker] TIA Portal V{tiaMajorVersion} Openness assemblies not found " +
                    $"(TiaPortalV{tiaMajorVersion}Dir, registry, default folder) — TIA calls will fail " +
                    $"until TIA Portal V{tiaMajorVersion} is installed or TiaPortalV{tiaMajorVersion}Dir points to its PublicAPI folder.");
                return;
            }

            foreach (var assemblyName in MainAssemblyNames(tiaMajorVersion))
            {
                try
                {
                    var loaded = Resolve(assemblyName, tiaMajorVersion, dllDirectory);
                    Console.Error.WriteLine(loaded is null
                        ? $"[SuperTia.Worker] {assemblyName} not found in {dllDirectory}"
                        : $"[SuperTia.Worker] {assemblyName} {loaded.GetName().Version} loaded from {loaded.Location}");
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[SuperTia.Worker] Loading {assemblyName} from {dllDirectory} failed: {ex.Message}");
                }
            }
        }
    }
}
