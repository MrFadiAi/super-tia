namespace SuperTia.Merge;

/// <summary>The command line or its combination with the configuration is wrong. The message is shown to the user.</summary>
public sealed class UsageException : Exception
{
    public UsageException(string message) : base(message) { }
}
