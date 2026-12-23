using System;
using System.Threading;

namespace Wander.Services;

/// <summary>
/// Several Wander windows can run at once ("New window"), but only one of them answers for the whole of Windows: the Open and Save windows of other
/// programs, the Explorer windows, Win+E. Otherwise each Wander shows its own "Save as" for the same question. When that Wander quits, another one takes over.
/// </summary>
internal static class SystemWatch
{
    /// <summary>This Wander is the one that answers.</summary>
    public static volatile bool Leading;

    /// <summary>Waits for its turn on a side thread, then calls <paramref name="leading"/> once (on that thread). The turn ends with the process, however it ends.</summary>
    public static void Start(string name, Action leading) => new Thread(() =>
    {
        var turn = new Mutex(false, @"Local\" + name);
        try { turn.WaitOne(); } catch (AbandonedMutexException) { }      // the one before was stopped: the turn is ours all the same
        Leading = true;
        leading();
        Thread.Sleep(Timeout.Infinite);      // a mutex belongs to its thread
        GC.KeepAlive(turn);
    }) { IsBackground = true, Name = "system-watch" }.Start();
}
