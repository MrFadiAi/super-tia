namespace SuperTia.McpServer.Trust;

/// <summary>
/// What TIA Portal's question costs a call, and what the call says instead of waiting for it. Before a TIA Portal
/// connects a program it does not trust, it asks the person at the screen whether it may, and the connect waits for
/// the answer. Nobody at the screen means minutes of waiting, and a caller that gave up long before (the app asks
/// its server for a minute). So a call reads the allow list first: a TIA Portal that would ask answers at once with
/// what to do, unless the call says that the person is asked (WorkerRequest.AskTrust).
/// </summary>
public static class TrustQuestion
{
    /// <summary>
    /// How long a call that asks the person waits for TIA Portal: the answer has to come while the app still
    /// listens to the call (it gives up after a minute).
    /// </summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(50);

    /// <summary>What a call answers when the TIA Portal of a major version would ask before it connects.</summary>
    public static string Text(int majorVersion) =>
        $"TIA Portal V{majorVersion} does not trust Super Tia yet: it would ask whether Super Tia may connect, and wait for the answer. "
        + "Approve Super Tia once (Super Tia > Settings > TIA Portal > Approve in TIA Portal; it needs administrator rights), "
        + $"or pick \"Ask in TIA Portal\" for V{majorVersion} in Super Tia's project picker and click \"Yes to all\" in TIA Portal.";

    /// <summary>What is said when every TIA Portal of the computer would ask before it connects.</summary>
    public static string Text() =>
        "TIA Portal does not trust Super Tia yet: it would ask whether Super Tia may connect, and wait for the answer. "
        + "Approve Super Tia once (Super Tia > Settings > TIA Portal > Approve in TIA Portal; it needs administrator rights), "
        + "or pick \"Ask in TIA Portal\" in Super Tia's project picker and click \"Yes to all\" in TIA Portal.";

    /// <summary>How the host hands the sentence on: with the "Error: " every failed call carries.</summary>
    private const string Prefix = "Error: ";

    /// <summary>
    /// Whether a reply of a call is the sentence for the TIA Portal of a major version: the call did not reach TIA
    /// Portal, so the reply says nothing about its project. Any other error is an error of the call itself.
    /// </summary>
    public static bool IsRefusal(string reply, int majorVersion) =>
        string.Equals(reply, Prefix + Text(majorVersion), StringComparison.OrdinalIgnoreCase);
}
