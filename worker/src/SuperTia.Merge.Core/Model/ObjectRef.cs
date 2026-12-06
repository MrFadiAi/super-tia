namespace SuperTia.Merge.Model;

/// <summary>Identity of an object inside a PLC: its kind, its group path below the root group and its name.</summary>
public sealed class ObjectRef : IEquatable<ObjectRef>
{
    public ObjectRef(ObjectKind kind, string groupPath, string name)
    {
        Kind = kind;
        GroupPath = groupPath ?? "";
        Name = name ?? "";
    }

    public ObjectKind Kind { get; }
    public string GroupPath { get; }
    public string Name { get; }

    public string Key => Kind + "|" + GroupPath + "|" + Name;
    public string DisplayName => (GroupPath.Length == 0 ? "" : GroupPath + "/") + Name;

    public bool Equals(ObjectRef? other) => other != null && Key == other.Key;
    public override bool Equals(object? obj) => Equals(obj as ObjectRef);
    public override int GetHashCode() => Key.GetHashCode();
    public override string ToString() => DisplayName;
}
