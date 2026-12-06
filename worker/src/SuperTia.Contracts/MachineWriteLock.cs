using System;
using System.IO;
using System.Threading;

namespace SuperTia.Contracts;

/// <summary>
/// One writer per machine. OpenCode starts one worker per working directory, and two sessions may work in the same
/// TIA Portal project: this named mutex of the operating system makes sure that no two of them write to a project,
/// compile, download, or start or stop a PLC at the same time. A process that ends, also when it crashes, lets go of
/// it. The thread that takes it is its holder: the TIA tools take it on the worker's main thread and a roll-out job
/// on the engine thread; each gives it back on the same thread.
/// </summary>
public sealed class MachineWriteLock
{
    /// <summary>The name of the mutex every Super Tia session of the computer shares.</summary>
    public const string GlobalName = "SuperTia.Write";

    /// <summary>The lock of the whole computer: the one the worker's TIA tools and the roll-out use.</summary>
    public static MachineWriteLock Shared { get; } = new(GlobalName);

    /// <summary>How long a request waits for the session that writes now; a download or a roll-out can take minutes.</summary>
    public static readonly TimeSpan DefaultWait = TimeSpan.FromMinutes(15);

    private readonly string _global;
    private readonly string _local;

    /// <summary>A lock of the given name; a test takes a name of its own so that it never meets a working Super Tia.</summary>
    public MachineWriteLock(string name)
    {
        Name = name;
        _global = @"Global\" + name;
        _local = @"Local\" + name;
    }

    public string Name { get; }

    /// <summary>
    /// Waits up to <paramref name="wait"/> for the lock. <paramref name="busy"/> says what the other session does
    /// when it kept the lock that long.
    /// </summary>
    public Held? Enter(string what, TimeSpan wait, out string? busy)
    {
        var mutex = Open();
        bool acquired;
        try
        {
            acquired = mutex.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            // The session that wrote ended without giving the lock back: its last change may be incomplete.
            Console.Error.WriteLine("[WRITE LOCK] the session that held it ended without finishing; the lock is taken over (" + what + ")");
            acquired = true;
        }

        if (acquired)
        {
            busy = null;
            return new Held(mutex, what);
        }

        mutex.Dispose();
        busy = "Another Super Tia session is writing to TIA Portal right now. Wait until it is finished, then try again. ("
            + what + " waited " + (int)wait.TotalSeconds + " s)";
        return null;
    }

    /// <summary>
    /// The mutex of the global namespace, which every session of the computer shares. A process that may not make or
    /// open one there (Windows keeps it from the sessions of other users) gets the mutex of its own session.
    /// </summary>
    private Mutex Open()
    {
        try
        {
            return new Mutex(false, _global);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException || ex is System.Security.SecurityException)
        {
            return new Mutex(false, _local);
        }
    }

    /// <summary>The lock in hand; disposing it gives it back on the thread that took it.</summary>
    public sealed class Held : IDisposable
    {
        private Mutex? _mutex;

        internal Held(Mutex mutex, string what)
        {
            _mutex = mutex;
            What = what;
        }

        /// <summary>What the holder does.</summary>
        public string What { get; }

        public void Dispose()
        {
            var mutex = _mutex;
            if (mutex == null) return;
            _mutex = null;
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not this thread's: the thread that took it ended, and the lock counts as abandoned.
            }

            mutex.Dispose();
        }
    }
}
