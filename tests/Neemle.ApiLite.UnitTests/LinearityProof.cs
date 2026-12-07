using System.Diagnostics;
using System.Runtime.ExceptionServices;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

// APIL-60 (QA F1 of ebe6ba9): the proof that some work takes time that follows the length of its text, which does not
// depend on how busy the host is. The first version gave one big run (400,000 repetitions) a wall-clock deadline of
// 20 s; inside the unit stage, beside 2,386 other tests on a host that other jobs share, rows that take 0.1-2 s alone
// missed it although the work was linear.
//
// So the proof is a RATIO of CPU times. The same work runs on a text of n repetitions and on one of 4n; linear work
// takes four times as long for the second, quadratic work sixteen times. The time is the CPU time of the thread that
// runs the work (ThreadClock), which a busy host and another thread's collection do not stretch; each size is run three
// times, each run after a collection, and the fastest run counts. The limit sits between the two, at 8 (and 20 ms
// over, for a size so small that the clock is all there is). Each run is on a thread of its own, not the pool's.
// The absolute backstops that keep a quadratic run from hanging the stage are in CPU time as well: a run that has
// used 30 s of CPU is quadratic (linear work on these texts needs seconds at the very most, quadratic work minutes)
// and fails the row, and the thread is left to finish on its own. Only where the CPU clock is not there (not
// Linux) is the backstop wall time, and then it is far above what a loaded host makes of the linear work.
internal static class LinearityProof
{
    private const int Growth = 4;

    private const double Limit = 8.0;

    private const int Runs = 3;

    private const int Attempts = 3;

    private static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(20);

    private static readonly TimeSpan CpuBackstop = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan WallBackstop = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    // Runs `work` on the text of `repeats` repetitions and on the text of four times as many, and fails unless the
    // second takes at most Limit times the CPU time of the first (plus the Slack) in one of three attempts: a pause
    // or a collection that falls on one size can make an attempt wrong, but not three in a row, and quadratic work
    // fails every attempt (it takes sixteen times as long, and the backstop ends it far sooner at these sizes).
    // `make` builds the text of a given number of repetitions; `work` gets the text and the number of repetitions it
    // holds, and asserts what the work must answer. A test of the proof itself gives a shorter CPU backstop.
    internal static void IsLinear(ITestOutputHelper output, int repeats, Func<int, string> make,
        Action<string, int> work, TimeSpan? cpuBackstop = null)
    {
        var backstop = cpuBackstop ?? CpuBackstop;
        Timed(make(repeats / Growth), repeats / Growth, work, backstop);
        var (small, large) = (make(repeats), make(repeats * Growth));
        var took = "";
        for (var attempt = 1; attempt <= Attempts; attempt++)
        {
            var (first, second) = (
                Fastest(small, repeats, work, backstop), Fastest(large, repeats * Growth, work, backstop));
            took = $"{repeats} repetitions took {first.TotalMilliseconds:F0} ms of CPU and {repeats * Growth} took "
                + $"{second.TotalMilliseconds:F0} ms (attempt {attempt})";
            output.WriteLine(took);
            if (second <= first * Limit + Slack) return;
        }

        Assert.Fail($"{took}: more than {Limit} times as long for {Growth} times the text, in {Attempts} attempts in a "
            + "row: the work is not linear");
    }

    private static TimeSpan Fastest(string text, int repeats, Action<string, int> work, TimeSpan backstop) =>
        Enumerable.Range(0, Runs).Select(_ => Timed(text, repeats, work, backstop)).Min();

    private static TimeSpan Timed(string text, int repeats, Action<string, int> work, TimeSpan backstop)
    {
        GC.Collect();
        Exception? failure = null;
        var (used, clock) = (TimeSpan.Zero, ThreadClock.None);
        var thread = new Thread(() =>
        {
            clock = ThreadClock.Own();
            used = Measure(() => work(text, repeats), e => failure = e);
        })
        {
            IsBackground = true,
        };
        thread.Start();
        Await(thread, () => clock, backstop);
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
        return used;
    }

    // Waits for the thread; fails the row when it has used the CPU backstop (or the wall backstop) and is not done.
    private static void Await(Thread thread, Func<int> clock, TimeSpan backstop)
    {
        var wall = Stopwatch.StartNew();
        while (!thread.Join(Poll))
        {
            if (ThreadClock.Of(clock()) > backstop || wall.Elapsed > WallBackstop)
                Assert.Fail($"no answer within {backstop.TotalSeconds} s of CPU: the work is not linear");
        }
    }

    private static TimeSpan Measure(Action run, Action<Exception> failed)
    {
        var start = ThreadClock.Now();
        try
        {
            run();
        }
        catch (Exception e)
        {
            failed(e);
        }

        return ThreadClock.Now() - start;
    }
}
