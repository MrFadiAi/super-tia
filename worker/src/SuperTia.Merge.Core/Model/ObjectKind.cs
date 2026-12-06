namespace SuperTia.Merge.Model;

/// <summary>What kind of TIA Portal object an export file holds.</summary>
public enum ObjectKind
{
    Block,
    Type,
    TagTable
}

/// <summary>Whether an object has an export file, and if not, why.</summary>
public enum ExportStatus
{
    Ok,
    Inconsistent,
    Unsupported,
    Failed
}

/// <summary>How a target object relates to the source object of the same family.</summary>
public enum DiffCategory
{
    Same,
    Changed,
    Missing,
    Extra,
    Relocated,
    Unexportable,
    Protected
}
