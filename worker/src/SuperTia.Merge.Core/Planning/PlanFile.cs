using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SuperTia.Merge.Planning;

/// <summary>Writes and reads the plan file: JSON with camel-case names and camel-case enumeration values.</summary>
public static class PlanFile
{
    public const int CurrentFormatVersion = 1;

    /// <summary>An id as the plan command makes it: "yyyyMMdd-HHmmss", with a serial number when that id was taken.</summary>
    public static bool IsPlanId(string text) => Regex.IsMatch(text ?? "", @"^\d{8}-\d{6}(-\d+)?$");

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static void Write(SyncPlan plan, string path)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(plan, Options) + Environment.NewLine, new UTF8Encoding(false));
    }

    /// <summary>
    /// Reads a plan file. A file that is not a plan, or that was written by another version of the tool,
    /// throws InvalidDataException; a missing file throws FileNotFoundException.
    /// </summary>
    public static SyncPlan Read(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) throw new FileNotFoundException("Plan file not found: " + path);
        SyncPlan plan;
        try
        {
            plan = JsonSerializer.Deserialize<SyncPlan>(File.ReadAllText(path), Options)
                ?? throw new JsonException("The file is empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(path + " is not a Super Tia plan file: " + ex.Message);
        }
        if (plan.FormatVersion != CurrentFormatVersion)
            throw new InvalidDataException(path + " has format version " + plan.FormatVersion
                + "; this version of Super Tia reads format version " + CurrentFormatVersion + ".");
        return Normalize(plan, path);
    }

    /// <summary>
    /// The file could have been edited by hand. Sync relies on a few things being in order, so they are checked
    /// here rather than in the middle of a write. A text that is missing or null counts as empty.
    /// </summary>
    private static SyncPlan Normalize(SyncPlan plan, string path)
    {
        plan.PlanId ??= "";
        plan.CreatedUtc ??= "";
        plan.ProjectPath ??= "";
        plan.SnapshotDir ??= "";
        plan.SnapshotCreatedUtc ??= "";
        plan.SourcePlc ??= "";
        plan.SourceFingerprint ??= "";
        plan.Family ??= "";
        plan.Only = (plan.Only ?? new List<string>()).Where(o => o != null).ToList()!;
        plan.Targets = (plan.Targets ?? new List<PlanTarget>()).Where(t => t != null).ToList()!;
        if (plan.SourcePlc.Length == 0 || plan.PlanId.Length == 0 || plan.ProjectPath.Length == 0 || plan.SnapshotDir.Length == 0)
            throw new InvalidDataException(path + " is not a complete plan: sourcePlc, planId, projectPath and snapshotDir are needed.");
        if (!Path.IsPathRooted(plan.SnapshotDir) || !Path.IsPathRooted(plan.ProjectPath))
            throw new InvalidDataException(path + " is not a complete plan: projectPath and snapshotDir must be absolute paths.");
        // The id and the PLC names become folder names under state\backups, so they may be nothing else.
        if (!IsFolderName(plan.PlanId))
            throw new InvalidDataException(path + ": the plan id '" + plan.PlanId + "' is not a plain folder name.");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var target in plan.Targets)
        {
            target.Plc ??= "";
            target.Device ??= "";
            target.Fingerprint ??= "";
            target.Operations = (target.Operations ?? new List<PlanOperation>()).Where(o => o != null).ToList()!;
            target.Warnings = (target.Warnings ?? new List<PlanWarning>()).Where(w => w != null).ToList()!;
            target.Problems = (target.Problems ?? new List<PlanProblem>()).Where(p => p != null).ToList()!;
            target.Protected = (target.Protected ?? new List<ProtectedObject>()).Where(p => p != null).ToList()!;
            target.LeftUntouched = (target.LeftUntouched ?? new List<string>()).Where(n => n != null).ToList()!;
            target.NotInScope = (target.NotInScope ?? new List<string>()).Where(n => n != null).ToList()!;
            if (target.Plc.Length == 0 || !IsHash(target.Fingerprint) || !IsFolderName(target.Plc))
                throw new InvalidDataException(path + ": target '" + target.Plc + "' has no PLC name, no fingerprint, or a name that is not a plain folder name.");
            // The same PLC twice would let the second run overwrite the backup of the first.
            if (!seen.Add(target.Plc))
                throw new InvalidDataException(path + ": target '" + target.Plc + "' is named twice.");
            foreach (var op in target.Operations)
            {
                op.Name ??= "";
                op.TargetName ??= "";
                op.BlockType ??= "";
                op.Description ??= "";
                op.SourceHash ??= "";
                op.TargetHash ??= "";
                op.TargetGroupPath ??= "";
                op.SourceGroupPath ??= "";
                op.TargetTable ??= "";
                op.SourceModified ??= "";
                op.TargetModified ??= "";
                op.Changes = (op.Changes ?? new List<string>()).Where(c => c != null).ToList()!;
                // The root group is the empty path, so TargetGroupPath may be empty; a tag or a constant names its table.
                var needsTable = (op.Kind == PlanOperationKind.UpsertTag || op.Kind == PlanOperationKind.UpsertConstant) && op.TargetTable.Length == 0;
                if (op.Name.Length == 0 || !IsHash(op.SourceHash) || (op.TargetHash.Length > 0 && !IsHash(op.TargetHash)) || needsTable)
                    throw new InvalidDataException(path + ": target '" + target.Plc + "' has an incomplete operation for '" + op.Name + "'.");
            }
            foreach (var warning in target.Warnings)
            {
                warning.ObjectName ??= "";
                warning.RelatedName ??= "";
                warning.Message ??= "";
            }
            foreach (var problem in target.Problems)
            {
                problem.ObjectName ??= "";
                problem.Message ??= "";
            }
            foreach (var o in target.Protected)
            {
                o.Name ??= "";
                o.Changes = (o.Changes ?? new List<string>()).Where(c => c != null).ToList()!;
            }
        }
        return plan;
    }

    /// <summary>A hash is 64 lowercase hex characters.</summary>
    private static bool IsHash(string hash) => hash.Length == 64 && hash.All(c => c >= '0' && c <= '9' || c >= 'a' && c <= 'f');

    /// <summary>Not empty, and nothing in it that would lead out of the folder it is used in or that Windows would change in a file name.</summary>
    private static bool IsFolderName(string name) =>
        name.Length > 0 && name != "." && name != ".." && name.Trim() == name && !name.EndsWith(".", StringComparison.Ordinal)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}
