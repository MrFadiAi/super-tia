namespace SuperTia.Merge.Window;

/// <summary>What the window says while TIA Portal gives no first result.</summary>
public static class Waiting
{
    /// <summary>
    /// The hint after 15 seconds without a first result. trusted says whether TIA Portal's allow list has exactly this
    /// program (see <see cref="PortalTrust"/>): then TIA Portal asks nothing, and the wait means that TIA Portal is busy
    /// or waits for an answer itself. Until 1 December 2026 the window always sent the user to the question of TIA Portal;
    /// he waited for a question that never came while TIA Portal was saving the project.
    /// </summary>
    public static string Hint(bool? trusted) => trusted switch
    {
        true => "TIA Portal does not answer yet. That happens when TIA Portal is busy, for example while it saves or compiles"
            + " the project, or while a window in TIA Portal waits for your answer: look at the TIA Portal window."
            + " TIA Portal trusts Super Tia, so it asks nothing."
            + " Super Tia goes on by itself when TIA Portal answers.",
        false => "Still waiting for TIA Portal. Look at the TIA Portal window: it asks whether Super Tia may connect. Click Yes to all there.",
        _ => "Still waiting for TIA Portal. Look at the TIA Portal window: it may ask whether Super Tia may connect. Click Yes to all there."
            + " When it asks nothing, TIA Portal is busy (for example while it saves or compiles the project);"
            + " Super Tia goes on by itself when it is done."
    };
}
