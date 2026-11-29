// APIL-29: the process group a nested process leads. BoundedProcess starts it through setsid, so the group id is the
// process's pid, and a sentinel member (a sleep with its streams closed) keeps the group, and so its id, in use until
// teardown. Linux does not give a pid out again while it is a live process's group id, so the one SIGKILL sent here
// can only reach the group BoundedProcess started; after it, the group is only probed (signal 0), never signalled.
// Scope: the group it starts. A descendant that leaves the group (setsid, setpgid) is not stopped; containing those
// would need a cgroup or a container of its own. Linux only: kill(2) on -pgid.
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Neemle.ApiLite.Tests;

internal sealed class ProcessGroup(int id)
{
    private const int SigKill = 9;
    private const int NoSuchProcess = 3; // ESRCH
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

    private int killed;

    public int Id { get; } = id;

    /// <summary>True while the group has at least one process (signal 0 to the group succeeds).</summary>
    public bool Exists() => kill(-Id, 0) == 0;

    /// <summary>True when no process of the group is left (signal 0 to the group fails with ESRCH).</summary>
    public bool IsEmpty() => kill(-Id, 0) != 0 && Marshal.GetLastPInvokeError() == NoSuchProcess;

    /// <summary>Sends SIGKILL to every process of the group, once; returns a line saying what happened.</summary>
    public string Kill()
    {
        if (Interlocked.Exchange(ref killed, 1) != 0) return $"Process group {Id} was already sent SIGKILL.";
        if (kill(-Id, SigKill) == 0) return $"Sent SIGKILL to process group {Id}.";
        var error = Marshal.GetLastPInvokeError();
        return error == NoSuchProcess
            ? $"Process group {Id} had no process left to kill."
            : $"Sending SIGKILL to process group {Id} failed with errno {error}.";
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
