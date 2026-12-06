namespace SuperTia.Merge;

/// <summary>tiamerge.json is missing, unreadable or inconsistent. The message is shown to the user.</summary>
public sealed class ConfigException : Exception
{
    public ConfigException(string message) : base(message) { }
}
