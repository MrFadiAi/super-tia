// Ported from the MIT-licensed Python host (dive-mcp-host, fork of
// OpenAgentPlatform/dive-mcp-host): dive_mcp_host/extraction/__init__.py (in-memory extraction
// cache) and dive_mcp_host/internal_tools/tools/list_extraction_cache.py (_format_cache_snapshot).
//
// In memory in the host process; entries expire after 30 minutes of INACTIVITY (sliding TTL -
// every cache hit refreshes the clock). Every entry carries a CacheProvenance (source project
// + TIA version), so a binding change can evict exactly the extractions that no longer belong.
// Process-local: a host restart loses all extractions (same as the Python host).

using System.Security.Cryptography;
using System.Text;

namespace SuperTia.McpServer.Analysis;

/// <summary>Where a cached extraction came from: the resolved source project (a path when one
/// is known, else the scanned project name, else the literal placeholder "open project") and
/// its TIA version.</summary>
public sealed record CacheProvenance(string SourceProject, DateTimeOffset CreatedAtUtc, int? TiaVersion);

/// <summary>One active cache entry as the listing shows it: age since creation, remaining idle
/// time, and the provenance, so the listing stays honest at the expiry boundary.</summary>
public sealed record CacheEntry(string Key, string Type, int AgeSeconds, int ExpiresInSeconds, string? SourceProject, int? TiaVersion);

public static class ExtractionCache
{
    /// <summary>30 minutes of inactivity (Python: _CACHE_TTL = 1800, now sliding on access).</summary>
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(1800);

    /// <summary>Injectable clock for deterministic tests; production leaves it alone.</summary>
    internal static Func<DateTimeOffset> Clock = () => DateTimeOffset.UtcNow;

    private static readonly object Gate = new();

    private sealed record Entry(object Result, CacheProvenance Meta, DateTimeOffset LastAccessUtc);

    private static readonly Dictionary<string, Entry> Store = new(StringComparer.Ordinal);

    /// <summary>The project placeholder stamped when neither an explicit path nor the session
    /// binding names the source project; rebind eviction sweeps these.</summary>
    public const string PlaceholderProject = "open project";

    /// <summary>Deterministic cache key from a source name (Python: _cache_key): "{prefix}:{md5 utf-8)[:12]}".</summary>
    public static string CacheKey(string sourceName, string prefix)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(sourceName));
        return prefix + ":" + Convert.ToHexString(hash).ToLowerInvariant()[..12];
    }

    /// <summary>Store an extraction result under its key, stamped with provenance. Prunes stale
    /// entries. Returns the key.</summary>
    public static string CacheResult(string sourceName, object result, string prefix, string? sourceProject = null, int? tiaVersion = null)
    {
        var key = CacheKey(sourceName, prefix);
        var now = Clock();
        lock (Gate)
        {
            Store[key] = new Entry(result, new CacheProvenance(sourceProject ?? PlaceholderProject, now, tiaVersion), now);
            PruneExpiredLocked(now);
        }

        return key;
    }

    /// <summary>The cached extraction for a key, or null when unknown or expired. A hit refreshes
    /// the entry's idle clock (sliding TTL): long sessions keep a hot extraction alive.</summary>
    public static object? GetCached(string key)
    {
        lock (Gate)
        {
            var now = Clock();
            if (!Store.TryGetValue(key, out var entry))
            {
                return null;
            }

            if (now - entry.LastAccessUtc > Ttl)
            {
                Store.Remove(key);
                return null;
            }

            Store[key] = entry with { LastAccessUtc = now };
            return entry.Result;
        }
    }

    /// <summary>Removes every entry whose provenance names one of the given projects (normalized,
    /// case-insensitive), every placeholder entry, and every unstamped legacy entry. Called when a
    /// session binding changes: extractions of the previously bound project no longer belong.</summary>
    public static int EvictForProjects(IEnumerable<string?> projectPaths)
    {
        var dropped = 0;
        lock (Gate)
        {
            var names = projectPaths
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => NormalizeProject(p!))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var key in Store.Keys.ToList())
            {
                var meta = Store[key].Meta;
                var stamped = NormalizeProject(meta.SourceProject);
                if (names.Contains(stamped) || meta.SourceProject == PlaceholderProject || meta.SourceProject.Length == 0)
                {
                    Store.Remove(key);
                    dropped++;
                }
            }
        }

        return dropped;
    }

    /// <summary>Case-insensitive, separator-insensitive project compare (same rule as the keys).</summary>
    private static string NormalizeProject(string path) => path.Replace('/', '\\').Trim();

    private static void PruneExpiredLocked(DateTimeOffset now)
    {
        foreach (var stale in Store.Where(p => now - p.Value.LastAccessUtc > Ttl).Select(p => p.Key).ToList())
        {
            Store.Remove(stale);
        }
    }

    /// <summary>Active entries with provenance and remaining idle time, sorted by key. Expired
    /// entries are removed here too, so the listing matches what GetCached will accept. The
    /// listing never refreshes LastAccess (browsing must not keep entries alive).</summary>
    public static IReadOnlyList<CacheEntry> CacheSnapshot()
    {
        var snapshot = new List<CacheEntry>();
        lock (Gate)
        {
            var now = Clock();
            PruneExpiredLocked(now);
            foreach (var (key, entry) in Store)
            {
                var age = (int)(now - entry.Meta.CreatedAtUtc).TotalSeconds;
                var expires = Math.Max(0, (int)(Ttl - (now - entry.LastAccessUtc)).TotalSeconds);
                snapshot.Add(new CacheEntry(key, entry.Result.GetType().Name, age, expires, entry.Meta.SourceProject, entry.Meta.TiaVersion));
            }
        }

        snapshot.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        return snapshot;
    }

    /// <summary>Forget every entry (tests).</summary>
    public static void Clear()
    {
        lock (Gate)
        {
            Store.Clear();
        }
    }

    /// <summary>Render a cache snapshot as the list_extraction_cache text: each entry with its
    /// provenance and remaining idle time; the footer states the sliding rule.</summary>
    public static string FormatCacheSnapshot(IReadOnlyList<CacheEntry> snapshot)
    {
        if (snapshot.Count == 0)
        {
            return "No cached extractions. Run extract_plc_blocks or extract_hmi_screens first.";
        }

        var lines = new List<string> { $"Cached extractions ({snapshot.Count}):" };
        foreach (var entry in snapshot)
        {
            var rtype = entry.Type;
            var label = rtype.Contains("Plc") ? "PLC" : rtype.Contains("Hmi") ? "HMI" : (rtype.Length > 0 ? rtype : "unknown");
            var age = entry.AgeSeconds;
            var expires = entry.ExpiresInSeconds;
            var project = string.IsNullOrEmpty(entry.SourceProject) ? "unknown source" : entry.SourceProject;
            lines.Add($"- {entry.Key}  [{label}, {age / 60}m{age % 60}s ago, {project}, expires in {expires / 60}m{expires % 60}s]");
        }

        lines.Add("");
        lines.Add("Entries expire after 30 minutes of inactivity (each cache hit refreshes them). Use query_plc_blocks / query_hmi_screens with a key for follow-ups.");
        return string.Join("\n", lines);
    }
}
