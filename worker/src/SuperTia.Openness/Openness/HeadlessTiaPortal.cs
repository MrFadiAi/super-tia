using System;
using Siemens.Engineering;
using SuperTia.Contracts;

namespace SuperTia.Openness.Openness;

/// <summary>A scoped, disposable TiaPortal WITHOUT user interface, for headless lifecycle work on
/// closed projects (archive of a closed .apNN, retrieve of a .zapNN) and read-only library listing.
/// Never touches WorkerSessionCache and never attaches: it spawns its own instance and always
/// disposes it. A headless instance cannot answer dialogs - confirmations are answered No, and the
/// trust precondition is enforced client-side (SendAsync refuses untrusted versions before the
/// request reaches this host) because a headless instance cannot show the approval question.</summary>
public sealed class HeadlessTiaPortal : IDisposable
{
    public TiaPortal Portal { get; }

    public HeadlessTiaPortal()
    {
        Portal = new TiaPortal(TiaPortalMode.WithoutUserInterface);
        Portal.Confirmation += OnConfirmation;
    }

    private void OnConfirmation(object? sender, ConfirmationEventArgs e)
    {
        // A headless instance cannot show a dialog: refuse every confirmation the API raises.
        Console.Error.WriteLine("[HEADLESS] confirmation refused: " + e.Caption);
        e.Result = ConfirmationResult.No;
    }

    public void Dispose()
    {
        try { Portal.Dispose(); }
        catch
        {
            // The instance may already be gone; disposing is best-effort.
        }
    }
}
