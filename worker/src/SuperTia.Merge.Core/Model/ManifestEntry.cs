namespace SuperTia.Merge.Model;

/// <summary>One row of a snapshot manifest: one object of one PLC.</summary>
public sealed class ManifestEntry
{
    public string Plc { get; set; } = "";
    public string Device { get; set; } = "";
    public string Family { get; set; } = "";
    public ObjectKind Kind { get; set; }

    /// <summary>OB, FB, FC, GlobalDB or InstanceDB for blocks; empty otherwise.</summary>
    public string BlockType { get; set; } = "";

    /// <summary>STL, SCL, DB and so on for blocks; empty otherwise.</summary>
    public string Language { get; set; } = "";

    /// <summary>Block number; 0 when the object has none.</summary>
    public int Number { get; set; }

    public string GroupPath { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>ModifiedDate of a block as "yyyy-MM-dd HH:mm:ss"; empty when unknown.</summary>
    public string Modified { get; set; } = "";

    public ExportStatus Status { get; set; }

    /// <summary>Why the object has no export file; empty when Status is Ok.</summary>
    public string Message { get; set; } = "";

    /// <summary>SHA-256 of the export file as lowercase hex; empty unless Status is Ok.</summary>
    public string Hash { get; set; } = "";

    public long Bytes { get; set; }

    /// <summary>
    /// The logical hash of the export (statement ids and whitespace around texts ignored), as ExportCanonical
    /// computes it; empty unless Status is Ok. Blocks are compared with it, because TIA Portal renumbers the
    /// statement ids of a block when it is imported.
    /// </summary>
    public string ContentHash { get; set; } = "";

    /// <summary>The hash that decides whether two objects are equal: the logical hash when there is one, otherwise the file hash.</summary>
    public string EqualityHash => ContentHash.Length > 0 ? ContentHash : Hash;

    public ObjectRef Ref => new ObjectRef(Kind, GroupPath, Name);
    public bool IsExported => Status == ExportStatus.Ok && Hash.Length > 0;
}
