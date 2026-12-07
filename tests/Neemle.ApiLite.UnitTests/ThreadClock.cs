using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Neemle.ApiLite.Tests;

// The CPU time the calling thread has used (user and system, from getrusage with RUSAGE_THREAD), which does not count
// the time the thread spent waiting for a CPU that other jobs were using or paused for another thread's collection.
// Where the call is not there (not Linux) it is the wall clock, which is what the proof then has.
internal static class ThreadClock
{
    private const int RusageThread = 1;

    // struct rusage on 64-bit Linux: two timevals (seconds, microseconds) and fourteen longs.
    private const int Longs = 18;

    [DllImport("libc", SetLastError = true)]
    private static extern int getrusage(int who, long[] usage);

    internal static TimeSpan Now()
    {
        var usage = new long[Longs];
        try
        {
            if (getrusage(RusageThread, usage) == 0)
                return Micro(usage[0], usage[1]) + Micro(usage[2], usage[3]);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // no such call here: the wall clock below
        }

        return Stopwatch.GetElapsedTime(0);
    }

    private static TimeSpan Micro(long seconds, long microseconds) =>
        TimeSpan.FromSeconds(seconds) + TimeSpan.FromTicks(microseconds * 10);
}
