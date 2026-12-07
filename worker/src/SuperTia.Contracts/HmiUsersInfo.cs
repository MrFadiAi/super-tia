namespace SuperTia.Contracts;

/// <summary>One read-only security entry: a user (or role) name with its permission text.</summary>
public class HmiUserEntryInfo
{
    public string Name { get; set; } = "";
    public string Permissions { get; set; } = "";
    public string? Active { get; set; }
}

/// <summary>The users of one device item's user-management feature.</summary>
public class HmiDeviceItemUsersInfo
{
    public string Device { get; set; } = "";
    public string ItemName { get; set; } = "";
    /// <summary>webserver / simple-webserver / opcua - the feature kind that answered.</summary>
    public string Kind { get; set; } = "";
    public List<HmiUserEntryInfo> Users { get; set; } = new();
    /// <summary>The honest per-feature refusal or note; null when the feature read cleanly.</summary>
    public string? Error { get; set; }
}

/// <summary>The users across the project's devices.</summary>
public class HmiUsersResultInfo
{
    public string Device { get; set; } = "";
    public List<HmiDeviceItemUsersInfo> Items { get; set; } = new();
}
