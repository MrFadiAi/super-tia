using System.Text.Json.Serialization;

namespace SuperTia.Merge.Planning;

public enum PlanOperationKind
{
    ImportType,
    ImportBlock,
    UpsertTag,
    UpsertConstant
}

/// <summary>One change to one object of one target PLC.</summary>
public sealed class PlanOperation
{
    public PlanOperationKind Kind { get; set; }

    /// <summary>Name of the object in the source. For a block or type it is also the name after the sync.</summary>
    public string Name { get; set; } = "";

    /// <summary>Name in the target when it differs from Name in letter case only; otherwise empty.</summary>
    public string TargetName { get; set; } = "";

    /// <summary>True when the target lacks the object and the sync creates it.</summary>
    public bool Create { get; set; }

    /// <summary>OB, FB, FC or GlobalDB for blocks; empty otherwise.</summary>
    public string BlockType { get; set; } = "";

    /// <summary>Block number; 0 for types, tags and constants.</summary>
    public int Number { get; set; }

    /// <summary>What it is: "STL FC 10", "SCL FB 20", "DB GlobalDB 5", "UDT", "Bool %I0.2", "Int := 2000".</summary>
    public string Description { get; set; } = "";

    /// <summary>
    /// SHA-256 of the source export in the snapshot's objects folder. The sync imports the file with this
    /// hash, so what was reviewed is what is imported. For a tag or constant it is the hash of the tag
    /// table export of the source that holds it.
    /// </summary>
    public string SourceHash { get; set; } = "";

    /// <summary>SHA-256 of the target's export; empty when the target lacks the object.</summary>
    public string TargetHash { get; set; } = "";

    /// <summary>
    /// Where the object is written: the group of the block or type (its group in the target, else the group
    /// of the source), or the path of the tag table (its group path and its name).
    /// </summary>
    public string TargetGroupPath { get; set; } = "";

    /// <summary>Group path of the block or type in the source, or the path of the tag table in the source.</summary>
    public string SourceGroupPath { get; set; } = "";

    /// <summary>Name of the tag table the tag or constant is written to; empty for blocks and types.</summary>
    public string TargetTable { get; set; } = "";

    public string SourceModified { get; set; } = "";
    public string TargetModified { get; set; } = "";

    /// <summary>How many PLCs of the family have the source's version and how many have the target's version of the object.</summary>
    public int SourceVersionPlcs { get; set; }
    public int TargetVersionPlcs { get; set; }

    /// <summary>What changes, as lines; empty for a new block or type.</summary>
    public List<string> Changes { get; set; } = new();

    /// <summary>
    /// True when the target already has the object in exactly this form, and only TIA Portal's compare would call it
    /// "different" although nothing differs. The sync copies it again the way TIA Portal copies, so that the compare
    /// shows it as identical; the target has nothing to lose. It is the case for an object TiaMerge wrote there by an
    /// import, and for a block or PLC data type that uses a PLC data type the plan replaces (<see cref="SameBecause"/>).
    /// </summary>
    public bool Same { get; set; }

    /// <summary>
    /// Why an object that is already the same is copied again: empty when an import of TiaMerge wrote it, else the
    /// name of the PLC data type it uses that the plan replaces. A compile that adapts a block to a changed PLC data
    /// type gives the block new dates on every PLC at its own time, so the compare would call it different after the
    /// copy.
    /// </summary>
    public string SameBecause { get; set; } = "";
}

public enum PlanWarningKind
{
    /// <summary>The block lives in another group in the target; it is replaced where it is.</summary>
    Relocated,
    /// <summary>The target's version was modified later than the source's; the source may be behind.</summary>
    TargetNewer,
    /// <summary>The target has a version of its own that is not the family majority; it will be overwritten.</summary>
    UniqueTargetVariant,
    /// <summary>Start values of a global DB, or the address of a tag, change; every change is listed.</summary>
    ValueChange,
    /// <summary>An FB whose interface changes; its instance DBs are updated by the compile.</summary>
    InstanceDbAffected,
    /// <summary>The target has objects that are not compiled; they are compiled along with the change.</summary>
    InconsistentTarget,
    /// <summary>An imported block uses an object that differs in the target and is not part of the plan.</summary>
    DependencyNotInPlan
}

public sealed class PlanWarning
{
    public PlanWarningKind Kind { get; set; }

    /// <summary>The object the warning is about; empty when it is about the whole PLC.</summary>
    public string ObjectName { get; set; } = "";

    /// <summary>The other object a dependency warning is about: the one that is used but not in the plan.</summary>
    public string RelatedName { get; set; } = "";

    public string Message { get; set; } = "";

    /// <summary>True when sync may only be carried out after these warnings were accepted explicitly (the command line does that with --accept-overwrite-warnings).</summary>
    [JsonIgnore]
    public bool NeedsAcceptance => Kind == PlanWarningKind.UniqueTargetVariant || Kind == PlanWarningKind.TargetNewer;
}

public enum PlanProblemKind
{
    /// <summary>A block gets a number that another block of the target already has.</summary>
    NumberInUse,
    /// <summary>A tag gets an address that another tag of the target already has.</summary>
    AddressInUse,
    /// <summary>An object of the source could not be exported, so it cannot be imported anywhere.</summary>
    InconsistentSource,
    /// <summary>The target's version of an object could not be exported, so there is no backup for it.</summary>
    TargetNotExportable,
    /// <summary>A protected object differs in structure, not only in values.</summary>
    ProtectedStructure
}

/// <summary>A reason why the plan cannot be carried out. Sync refuses a plan with any problem.</summary>
public sealed class PlanProblem
{
    public PlanProblemKind Kind { get; set; }
    public string ObjectName { get; set; } = "";
    public string Message { get; set; } = "";
}

/// <summary>A protected object of the family that differs; sync never writes it.</summary>
public sealed class ProtectedObject
{
    public string Name { get; set; } = "";

    /// <summary>What differs, as lines.</summary>
    public List<string> Changes { get; set; } = new();
}

public sealed class PlanTarget
{
    public string Plc { get; set; } = "";
    public string Device { get; set; } = "";

    /// <summary>Hash over every object of the PLC. Sync refuses the plan when the PLC has another fingerprint.</summary>
    public string Fingerprint { get; set; } = "";

    public List<PlanOperation> Operations { get; set; } = new();
    public List<PlanWarning> Warnings { get; set; } = new();
    public List<PlanProblem> Problems { get; set; } = new();

    /// <summary>Protected objects that differ, with what differs. They are never written.</summary>
    public List<ProtectedObject> Protected { get; set; } = new();

    /// <summary>Objects that exist only in the target, and instance DBs that differ: nothing is done with them.</summary>
    public List<string> LeftUntouched { get; set; } = new();

    /// <summary>Objects that differ but do not match --only.</summary>
    public List<string> NotInScope { get; set; } = new();
}

/// <summary>What sync will do to which PLC. Written to a file by plan, read by sync and rollback.</summary>
public sealed class SyncPlan
{
    public int FormatVersion { get; set; } = PlanFile.CurrentFormatVersion;

    /// <summary>Time the plan was made, "yyyyMMdd-HHmmss"; also the name of the plan file and of the backup folder.</summary>
    public string PlanId { get; set; } = "";

    public string CreatedUtc { get; set; } = "";
    public string ProjectPath { get; set; } = "";

    /// <summary>The snapshot the plan was made from. Sync imports the source objects from it.</summary>
    public string SnapshotDir { get; set; } = "";
    public string SnapshotCreatedUtc { get; set; } = "";
    public string SourcePlc { get; set; } = "";
    public string Family { get; set; } = "";

    /// <summary>The --only globs; empty when the plan covers every object.</summary>
    public List<string> Only { get; set; } = new();

    /// <summary>How many PLCs of the family the snapshot holds. Versions are compared among these: a snapshot of a few PLCs does not know the whole family.</summary>
    public int FamilyPlcsInSnapshot { get; set; }

    /// <summary>
    /// Hash over every object of the source PLC as it was in the snapshot the plan was made from. The sync
    /// exports the source again before the first write and refuses the plan when it changed in the meantime:
    /// what was reviewed must be what is rolled out.
    /// </summary>
    public string SourceFingerprint { get; set; } = "";

    public List<PlanTarget> Targets { get; set; } = new();

    [JsonIgnore]
    public bool HasProblems => Targets.Any(t => t.Problems.Count > 0);

    [JsonIgnore]
    public bool NeedsAcceptance => Targets.Any(t => t.Warnings.Any(w => w.NeedsAcceptance));

    /// <summary>The PLC software names of the targets.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> TargetPlcs => Targets.Select(t => t.Plc).ToList();
}
