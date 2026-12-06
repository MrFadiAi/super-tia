using System.Text.Json;

namespace SuperTia.McpServer.Merge;

/// <summary>
/// The identity guard: a group roll-out must not write ONE source version of an object over
/// per-machine values that differ across the ticked PLCs (the live case: DB_LIJN with its
/// PLATFORM_NUMMER was about to be written to 12 of 13 PLCs, each holding its own number).
/// Detection is Super Tia-side post-processing over the plan/screen JSON plus the snapshot
/// manifest - the engine is untouched. The guard fails open: unreadable or partial state yields
/// no rows (the engine's own plan/source fingerprints still guard staleness), and tag/constant
/// rows are out of scope because their rows hash whole tables (heterogeneity math would over-flag;
/// the engine's own ValueChange warning remains their surfacing).
/// </summary>
public static class IdentityGuard
{
    public sealed record RiskRow(string Name, string Kind, IReadOnlyList<string> Plcs, int Versions);

    /// <summary>The assessment: risk rows plus a note when the state could not be read (fail-open).</summary>
    public sealed record Assessment(IReadOnlyList<RiskRow> Rows, string Note)
    {
        public bool HasRisk => Rows.Count > 0;
    }

    // ------------------------------------------------------------------ plan mode

    /// <summary>
    /// Reads a plan JSON (the plan file's camelCase shape) and the snapshot manifest CSV text.
    /// A row is value-scoped when an operation carries a " : start value " change line or the
    /// target carries a "start values change:" warning. A value-scoped write to two or more
    /// targets whose current content hashes show two or more distinct versions (targets already
    /// equal to the source are excluded - stepped roll-outs stay unflagged) is an identity risk.
    /// </summary>
    public static Assessment AssessPlan(string planJson, string? manifestCsv)
    {
        var manifest = ParseManifest(manifestCsv);
        try
        {
            using var document = JsonDocument.Parse(planJson);
            var root = document.RootElement;
            var sourcePlc = Text(root, "sourcePlc");
            var rows = new List<RiskRow>();
            if (root.TryGetProperty("targets", out var targets) && targets.ValueKind == JsonValueKind.Array)
            {
                foreach (var group in ValueScopedBlocks(root))
                {
                    var sourceHash = ManifestHash(manifest, sourcePlc, group.Key.Name);
                    var hashes = DistinctHashes(manifest, group.Value, group.Key.Name, sourceHash);
                    if (group.Value.Count >= 2 && hashes.Count >= 2)
                        rows.Add(new RiskRow(group.Key.Name, group.Key.Kind, group.Value, hashes.Count));
                }
            }
            return new Assessment(rows, "");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new Assessment(Array.Empty<RiskRow>(), "identity guard could not read the plan (" + ex.GetType().Name + ": " + ex.Message + "); no rows");
        }
    }

    // ------------------------------------------------------------------ screen mode

    /// <summary>
    /// Reads a Review screen JSON (state "Review", snapshotDir, source.plc, tickedTargets,
    /// tickedObjects, objects[] with name/valueChanges/same) and the manifest CSV text of the
    /// screen's snapshot folder. Same detection as plan mode, over the window flow's objects.
    /// </summary>
    public static Assessment AssessScreen(string screenJson, string? manifestCsv)
    {
        var manifest = ParseManifest(manifestCsv);
        try
        {
            using var document = JsonDocument.Parse(screenJson);
            var root = document.RootElement;
            if (!string.Equals(Text(root, "state"), "Review", StringComparison.OrdinalIgnoreCase))
                return new Assessment(Array.Empty<RiskRow>(), "");
            var sourcePlc = Text(TextProperty(root, "source"), "plc");
            var tickedTargets = Strings(root, "tickedTargets");
            var tickedObjects = new HashSet<string>(Strings(root, "tickedObjects"), StringComparer.OrdinalIgnoreCase);
            var rows = new List<RiskRow>();
            if (root.TryGetProperty("objects", out var objects) && objects.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in objects.EnumerateArray())
                {
                    var name = Text(element, "name");
                    if (name.Length == 0 || !tickedObjects.Contains(name)) continue;
                    if (Bool(element, "same")) continue;
                    if (Strings(element, "valueChanges").Count == 0) continue;
                    // Which targets receive this object: those where it will be replaced, intersected
                    // with the ticked targets; without replacedOn, every ticked target gets it.
                    var replacedOn = Strings(element, "replacedOn");
                    var targets = replacedOn.Count > 0
                        ? tickedTargets.Where(replacedOn.Contains).ToList()
                        : tickedTargets;
                    var sourceHash = ManifestHash(manifest, sourcePlc, name);
                    var hashes = DistinctHashes(manifest, targets, name, sourceHash);
                    if (targets.Count >= 2 && hashes.Count >= 2)
                        rows.Add(new RiskRow(name, "block", targets, hashes.Count));
                }
            }
            return new Assessment(rows, "");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new Assessment(Array.Empty<RiskRow>(), "identity guard could not read the screen (" + ex.GetType().Name + ": " + ex.Message + "); no rows");
        }
    }

    /// <summary>The refusal text a caller sees: every row named concretely, and how to proceed.</summary>
    public static string RefusalText(IReadOnlyList<RiskRow> rows) =>
        "Identity risk: "
        + string.Join("; ", rows.Select(r => "'" + r.Name + "' would be written to " + r.Plcs.Count
            + " PLCs that currently hold " + r.Versions + " different versions of it - the same values would go to all of them"))
        + ". This can overwrite per-machine values (line numbers, machine identity). "
        + "Repeat the action with acceptIdentityRisk=true only after you checked every named row.";

    // ------------------------------------------------------------------ internals

    /// <summary>Groups the value-scoped block/type writes of a plan by (kind, name) across its targets.</summary>
    private static Dictionary<(string Kind, string Name), List<string>> ValueScopedBlocks(JsonElement root)
    {
        var groups = new Dictionary<(string Kind, string Name), List<string>>(PlcNameComparer.Instance);
        if (!root.TryGetProperty("targets", out var targets) || targets.ValueKind != JsonValueKind.Array) return groups;
        foreach (var target in targets.EnumerateArray())
        {
            var plc = Text(target, "plc");
            if (plc.Length == 0) continue;
            if (target.TryGetProperty("operations", out var operations) && operations.ValueKind == JsonValueKind.Array)
            {
                foreach (var op in operations.EnumerateArray())
                {
                    var kind = MapKind(Text(op, "kind"));
                    if (kind.Length == 0 || Bool(op, "create") || Bool(op, "same")) continue;
                    var name = Text(op, "name");
                    var valueChange = Strings(op, "changes").Any(c => c.Contains(" : start value ", StringComparison.OrdinalIgnoreCase));
                    if (!valueChange)
                        valueChange = ObjectStrings(target, "warnings", "message")
                            .Any(m => m.StartsWith("start values change:", StringComparison.OrdinalIgnoreCase));
                    if (!valueChange) continue;
                    var key = (kind, name);
                    if (!groups.TryGetValue(key, out var plcs)) groups[key] = plcs = new List<string>();
                    if (!plcs.Contains(plc)) plcs.Add(plc);
                }
            }
        }
        return groups;
    }

    /// <summary>Manifest rows: (plc, name) -> contentHash, kind-agnostic (the manifest is keyed by plc+name; the plan row's kind decides the risk, not the lookup).</summary>
    private static Dictionary<(string Plc, string Name), string> ParseManifest(string? csv)
    {
        var map = new Dictionary<(string Plc, string Name), string>(PlcNameComparer.Instance);
        if (string.IsNullOrEmpty(csv)) return map;
        foreach (var line in csv.Split('\n').Skip(1))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var fields = SuperTia.Merge.Csv.ParseLine(line.TrimEnd('\r'));
            if (fields.Length < 15) continue;
            var hash = fields[14];
            if (hash.Length == 0) continue;
            map[(fields[0], fields[8])] = hash;
        }
        return map;
    }

    private static string ManifestHash(Dictionary<(string Plc, string Name), string> manifest, string plc, string name) =>
        manifest.TryGetValue((plc, name), out var hash) ? hash : "";

    private static HashSet<string> DistinctHashes(Dictionary<(string Plc, string Name), string> manifest, IReadOnlyList<string> plcs, string name, string sourceHash)
    {
        var hashes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var plc in plcs)
            if (manifest.TryGetValue((plc, name), out var hash) && hash.Length > 0 && !string.Equals(hash, sourceHash, StringComparison.Ordinal))
                hashes.Add(hash);
        return hashes;
    }

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static JsonElement TextProperty(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Object ? value : default;

    private static bool Bool(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;

    private static List<string> ObjectStrings(JsonElement element, string property, string inner)
    {
        var list = new List<string>();
        if (element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object) list.Add(Text(item, inner));
        return list;
    }

    private static List<string> Strings(JsonElement element, string property)
    {
        var list = new List<string>();
        if (element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String) list.Add(item.GetString() ?? "");
        return list;
    }

    /// <summary>Case-insensitive comparer for (plc, name) and (kind, name) tuple keys - StringComparer does not implement the tuple equality.</summary>
    private sealed class PlcNameComparer : IEqualityComparer<(string A, string B)>
    {
        public static readonly PlcNameComparer Instance = new();
        public bool Equals((string A, string B) x, (string A, string B) y) =>
            string.Equals(x.A, y.A, StringComparison.OrdinalIgnoreCase) && string.Equals(x.B, y.B, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string A, string B) x) => HashCode.Combine(x.A.ToUpperInvariant(), x.B.ToUpperInvariant());
    }

    private static readonly PlcNameComparer KindNameComparer = PlcNameComparer.Instance;

    /// <summary>ImportBlock/ImportType plan kinds map to manifest kinds; tag and constant writes stay out of scope.</summary>
    private static string MapKind(string planKind) =>
        planKind.Equals("importBlock", StringComparison.OrdinalIgnoreCase) ? "block"
        : planKind.Equals("importType", StringComparison.OrdinalIgnoreCase) ? "type"
        : "";
}