// APIL-29: the process group a nested process leads (BoundedProcess starts it through setsid, so its group id is its
// pid and every descendant inherits the group, also after the leader has exited). Linux only: kill(2) on -pgid.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Neemle.ApiLite.Tests;

internal sealed class ProcessGroup(int id)
{
    private const int SigKill = 9;
    private const int NoSuchProcess = 3; // ESRCH
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

    // Once the group is seen empty its id may be reused, so it is never signalled again.
    private volatile bool emptySeen;

    public int Id { get; } = id;

    /// <summary>True while the group has at least one process (signal 0 to the group succeeds).</summary>
    public bool Exists() => !emptySeen && kill(-Id, 0) == 0;

    /// <summary>
    /// True when no process of the group is left (signal 0 to the group fails with ESRCH). Only meaningful once the
    /// group has been formed: BoundedProcess.Start waits for that.
    /// </summary>
    public bool IsEmpty()
    {
        if (emptySeen) return true;
        emptySeen = kill(-Id, 0) != 0 && Marshal.GetLastPInvokeError() == NoSuchProcess;
        return emptySeen;
    }

    /// <summary>Sends SIGKILL to every process of the group; returns a line saying what happened.</summary>
    public string Kill()
    {
        if (IsEmpty()) return $"Process group {Id} was already empty.";
        return kill(-Id, SigKill) == 0 || Marshal.GetLastPInvokeError() == NoSuchProcess
            ? $"Sent SIGKILL to process group {Id}."
            : $"Sending SIGKILL to process group {Id} failed with errno {Marshal.GetLastPInvokeError()}.";
    }

    /// <summary>Waits up to the bound for the group to be empty.</summary>
    public bool WaitEmpty(TimeSpan bound)
    {
        var clock = Stopwatch.StartNew();
        while (!IsEmpty())
        {
            if (clock.Elapsed >= bound) return false;
            Thread.Sleep(Poll);
        }
        return true;
    }

    [DllImport("libc", SetLastError = true)]
    private static extern int kill(int pid, int signal);
}
