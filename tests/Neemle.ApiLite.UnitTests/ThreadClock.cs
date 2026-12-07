using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Neemle.ApiLite.Tests;

// The CPU time of a thread (from clock_gettime on the thread's own CPU clock), which does not count the time the
// thread spent waiting for a CPU that other jobs were using or paused for another thread's collection. Own is the
// clock id of the calling thread, which another thread may read with Of while the thread runs. Where the calls are not
// there (not Linux) Now is the wall clock and Of knows nothing, which is what the proof then has.
internal static class ThreadClock
{
    internal const int None = -1;

    // CLOCK_THREAD_CPUTIME_ID: the CPU clock of the calling thread.
    private const int OfThisThread = 3;

    [DllImport("libc", SetLastError = true)]
    private static extern int clock_gettime(int clock, long[] time);

    [DllImport("libc")]
    private static extern ulong pthread_self();

    [DllImport("libc")]
    private static extern int pthread_getcpuclockid(ulong thread, out int clock);

    internal static TimeSpan Now() => Read(OfThisThread) ?? Stopwatch.GetElapsedTime(0);

    internal static int Own()
    {
        try
        {
            return pthread_getcpuclockid(pthread_self(), out var clock) == 0 ? clock : None;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return None;
        }
    }

    // The CPU time used so far by the thread whose clock it is; null when there is no such clock or the thread is gone.
    internal static TimeSpan? Of(int clock) => clock == None ? null : Read(clock);

    private static TimeSpan? Read(int clock)
    {
        var time = new long[2];
        try
        {
            return clock_gettime(clock, time) == 0
                ? TimeSpan.FromSeconds(time[0]) + TimeSpan.FromTicks(time[1] / 100)
                : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }
}
