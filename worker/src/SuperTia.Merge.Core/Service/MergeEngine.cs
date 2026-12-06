using System.Collections.Concurrent;

namespace SuperTia.Merge.Service;

/// <summary>
/// The one thread that touches TIA Portal for the roll-out engine. TIA Openness is not thread-safe and TiaMerge
/// expects nothing else to use the project while a job runs, so every action runs here, one at a time, in the
/// order they came: a short action waits for a running job (the dispatcher blocks), a long action is posted and
/// ends later (the job). The thread is an MTA thread, as the V18 help recommends for Openness.
/// </summary>
public sealed class MergeEngineThread : IDisposable
{
    private readonly BlockingCollection<Action> _queue = new();
    private readonly Thread _thread;
    private int _busy;
    private bool _disposed;

    public MergeEngineThread(string name)
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = name };
        try { _thread.SetApartmentState(ApartmentState.MTA); }
        catch (PlatformNotSupportedException) { }
        _thread.Start();
    }

    /// <summary>True while a work item runs (so while a job runs).</summary>
    public bool IsBusy => Volatile.Read(ref _busy) != 0;

    /// <summary>Queues work; it runs when the work before it is done.</summary>
    public void Post(Action work)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(MergeEngineThread));
        _queue.Add(work);
    }

    /// <summary>Queues work and waits for it: the call blocks until the work before it and this work are done.</summary>
    public object? Run(Func<object?> work)
    {
        var completion = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try { completion.SetResult(work()); }
            catch (Exception ex) { completion.SetException(ex); }
        });
        return completion.Task.GetAwaiter().GetResult();
    }

    private void Loop()
    {
        foreach (var work in _queue.GetConsumingEnumerable())
        {
            Volatile.Write(ref _busy, 1);
            try { work(); }
            catch (Exception) { /* The work item reports its own failures; the thread must never end. */ }
            finally { Volatile.Write(ref _busy, 0); }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _queue.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(10));
    }
}
