using System.Text;
using System.Text.Json;

namespace SuperTia.Merge.Model;

/// <summary>Content of snapshot.json.</summary>
public sealed class SnapshotInfo
{
    public string ToolVersion { get; set; } = "";
    public string ProjectPath { get; set; } = "";
    public string CreatedUtc { get; set; } = "";
    public List<PlcInfo> Plcs { get; set; } = new();
}

/// <summary>
/// A read-only snapshot of exported objects: snapshot.json, manifest.csv and objects/&lt;sha256&gt;.xml.
/// Equal objects are stored once, under the hash of their content.
/// </summary>
public sealed class Snapshot
{
    public const string InfoFileName = "snapshot.json";
    public const string ManifestFileName = "manifest.csv";

    public static readonly string[] ManifestColumns =
    {
        "plc", "device", "family", "kind", "blockType", "language", "number", "groupPath", "name",
        "modified", "status", "message", "hash", "bytes", "contentHash"
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private Snapshot(string dir, SnapshotInfo info, List<ManifestEntry> entries)
    {
        Dir = dir;
        ProjectPath = info.ProjectPath;
        CreatedUtc = info.CreatedUtc;
        ToolVersion = info.ToolVersion;
        Plcs = info.Plcs;
        Entries = entries;
    }

    public string Dir { get; }
    public string ProjectPath { get; }
    public string CreatedUtc { get; }

    /// <summary>The version of TiaMerge that made the reading; empty for a file that does not say.</summary>
    public string ToolVersion { get; }
    public IReadOnlyList<PlcInfo> Plcs { get; }
    public IReadOnlyList<ManifestEntry> Entries { get; }

    public string ObjectPath(string hash) => Path.Combine(Dir, "objects", hash + ".xml");

    public IReadOnlyList<ManifestEntry> EntriesOf(string plc) =>
        Entries.Where(e => string.Equals(e.Plc, plc, StringComparison.OrdinalIgnoreCase)).ToList();

    public IReadOnlyList<PlcInfo> PlcsOfFamily(string family) => Plcs.Where(p => p.Family == family).ToList();

    public IReadOnlyList<string> Families => Plcs.Select(p => p.Family).Where(f => f.Length > 0).Distinct().ToList();

    public ManifestEntry? Find(string plc, ObjectRef obj) =>
        Entries.FirstOrDefault(e => string.Equals(e.Plc, plc, StringComparison.OrdinalIgnoreCase) && e.Ref.Equals(obj));

    /// <summary>What snapshot.json says about a reading: its project, when it was made, its PLCs. The manifest is not read.</summary>
    public static SnapshotInfo ReadInfo(string dir)
    {
        var infoPath = Path.Combine(Path.GetFullPath(dir), InfoFileName);
        if (!File.Exists(infoPath)) throw new FileNotFoundException("Not a snapshot folder (snapshot.json is missing): " + dir);
        return JsonSerializer.Deserialize<SnapshotInfo>(File.ReadAllText(infoPath), JsonOptions) ?? new SnapshotInfo();
    }

    public static Snapshot Load(string dir)
    {
        dir = Path.GetFullPath(dir);
        var info = ReadInfo(dir);
        // One hash vocabulary per process: a snapshot whose logical hashes were computed before the
        // export-metadata stripping (see ExportCanonical.StripMetadata) must not mix into a new run -
        // its EqualityHashes would compare as changed against freshly stripped exports.
        if (!string.Equals(info.ToolVersion, Tool.Version, StringComparison.Ordinal))
            throw new InvalidDataException("The snapshot in " + dir + " was written by " + (string.IsNullOrEmpty(info.ToolVersion) ? "an older version" : "Super Tia " + info.ToolVersion)
                + " and not this version (" + Tool.Version + ") of Super Tia. Take a new snapshot: " + Path.Combine(dir, ManifestFileName));
        var manifestPath = Path.Combine(dir, ManifestFileName);
        if (!File.Exists(manifestPath)) throw new FileNotFoundException("Snapshot manifest is missing: " + manifestPath);

        var entries = new List<ManifestEntry>();
        var headerSeen = false;
        foreach (var line in File.ReadLines(manifestPath))
        {
            if (line.Length == 0) continue;
            var fields = Csv.ParseLine(line);
            if (!headerSeen)
            {
                headerSeen = true;
                if (!fields.SequenceEqual(ManifestColumns))
                {
                    // Snapshots of TiaMerge 0.1 end after "bytes" and have no logical hash. They cannot be used
                    // for a plan: after a sync the tool must tell an unchanged block from a changed one.
                    var previous = ManifestColumns.Take(ManifestColumns.Length - 1);
                    if (fields.SequenceEqual(previous))
                        throw new InvalidDataException("The snapshot in " + dir + " was written by an older version of Super Tia. Take a new snapshot: " + manifestPath);
                    throw new InvalidDataException("Unexpected manifest header in " + manifestPath + ": " + line);
                }
                continue;
            }
            entries.Add(ParseEntry(fields, manifestPath));
        }
        return new Snapshot(dir, info, entries);
    }

    public static void Write(string dir, string projectPath, IEnumerable<PlcInfo> plcs, IEnumerable<ManifestEntry> entries)
    {
        dir = Path.GetFullPath(dir);
        Directory.CreateDirectory(Path.Combine(dir, "objects"));
        var info = new SnapshotInfo
        {
            ToolVersion = Tool.Version,
            ProjectPath = projectPath,
            CreatedUtc = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
            Plcs = plcs.ToList()
        };
        File.WriteAllText(Path.Combine(dir, InfoFileName), JsonSerializer.Serialize(info, JsonOptions), new UTF8Encoding(false));

        var lines = new List<string> { Csv.FormatLine(ManifestColumns) };
        lines.AddRange(entries
            .OrderBy(e => e.Plc, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Kind)
            .ThenBy(e => e.GroupPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .Select(FormatEntry));
        File.WriteAllLines(Path.Combine(dir, ManifestFileName), lines, new UTF8Encoding(false));
    }

    private static ManifestEntry ParseEntry(string[] f, string manifestPath)
    {
        if (f.Length != ManifestColumns.Length)
            throw new InvalidDataException("Manifest row has " + f.Length + " fields instead of " + ManifestColumns.Length + " in " + manifestPath);
        ObjectKind kind;
        ExportStatus status;
        int number;
        long bytes;
        return new ManifestEntry
        {
            Plc = f[0],
            Device = f[1],
            Family = f[2],
            Kind = Enum.TryParse(f[3], true, out kind) ? kind : ObjectKind.Block,
            BlockType = f[4],
            Language = f[5],
            Number = int.TryParse(f[6], out number) ? number : 0,
            GroupPath = f[7],
            Name = f[8],
            Modified = f[9],
            Status = Enum.TryParse(f[10], true, out status) ? status : ExportStatus.Failed,
            Message = f[11],
            Hash = f[12],
            Bytes = long.TryParse(f[13], out bytes) ? bytes : 0,
            ContentHash = f[14]
        };
    }

    private static string FormatEntry(ManifestEntry e) => Csv.FormatLine(new[]
    {
        OneLine(e.Plc), OneLine(e.Device), OneLine(e.Family), e.Kind.ToString(), OneLine(e.BlockType), OneLine(e.Language),
        e.Number.ToString(), OneLine(e.GroupPath), OneLine(e.Name), OneLine(e.Modified), e.Status.ToString(),
        OneLine(e.Message), e.Hash, e.Bytes.ToString(), e.ContentHash
    });

    /// <summary>Manifest rows are one line each, so line breaks inside a field become spaces.</summary>
    private static string OneLine(string value) => (value ?? "").Replace("\r", " ").Replace("\n", " ");
}
