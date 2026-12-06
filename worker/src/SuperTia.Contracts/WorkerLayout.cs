using System;
using System.IO;

namespace SuperTia.Contracts
{
    /// <summary>
    /// Where the parts of the worker lie. TIA Portal trusts the starter by its path too, so Super Tia keeps
    /// the starter at a path that stays while the builds under it change: the host then runs from
    /// <c>&lt;kept&gt;\builds\&lt;build&gt;\</c> and the starter lies two folders above it, with the version
    /// assemblies beside the host. Beside the host of an installation, and in a source checkout, the starter
    /// lies next to the host together with the version assemblies. Pure: what exists is passed in.
    /// </summary>
    public static class WorkerLayout
    {
        /// <summary>The file name of the stable starter.</summary>
        public const string StarterExeName = "SuperTia.Worker.exe";

        /// <summary>
        /// The environment variable by which the host tells the starter the folder that holds
        /// <c>v16\</c>, <c>v18\</c> and <c>v21\</c>: the host's own folder, when the starter does not lie
        /// beside them.
        /// </summary>
        public const string HomeVariable = "SUPERTIA_WORKER_HOME";

        /// <summary>
        /// The starter for a host that runs from <paramref name="hostDirectory"/>: beside the host, else two
        /// folders above it. Null when neither is there.
        /// </summary>
        public static string? FindStarter(string hostDirectory, Func<string, bool> fileExists)
        {
            var beside = Path.Combine(hostDirectory, StarterExeName);
            if (fileExists(beside)) return beside;

            var parent = Path.GetDirectoryName(hostDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (parent is null) return null;

            var kept = Path.GetDirectoryName(parent);
            if (kept is null) return null;

            var starter = Path.Combine(kept, StarterExeName);
            return fileExists(starter) ? starter : null;
        }

        /// <summary>
        /// The folder with the version assemblies for a starter in <paramref name="starterDirectory"/>: the
        /// folder the host named, else the starter's own.
        /// </summary>
        public static string VersionHome(string starterDirectory, string? named)
        {
            var text = named?.Trim();
            return string.IsNullOrEmpty(text) ? starterDirectory : Path.GetFullPath(text);
        }
    }
}
