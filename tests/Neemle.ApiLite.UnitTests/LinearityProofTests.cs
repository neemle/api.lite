using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

namespace Neemle.ApiLite.Tests;

// APIL-60 (QA N2 of 25918dc): the proof that a text is read in linear time (LinearityProof) is itself proved. Its rows
// in GeneratedTextLinearityTests only say that the real code passes; they cannot tell a proof that fails quadratic
// work from one that fails nothing (an attempts loop that always returns, a limit of 1000, the large size measured on
// the small text, a CPU clock that was never found). These rows use work that costs exactly the CPU time it is told to:
// linear work must pass, quadratic work must fail, a failure inside the work must come out of the proof, a run past
// the CPU backstop must fail, and the clock must be the thread's CPU clock.
[Trait("Layer", "Unit")]
public sealed class LinearityProofTests(ITestOutputHelper output)
{
    // The CPU time per repetition of the linear work, and the divisor of the quadratic work (n * n / 100 microseconds,
    // which is the same cost as the linear work at 2,000 repetitions and sixteen times that at 8,000).
    private const double LinearMicroseconds = 20;

    private const double QuadraticDivisor = 100;

    private const int Repeats = 2_000;

    private static string Text(int n) => new('x', n);

    private static void SpinFor(double microseconds)
    {
        var start = ThreadClock.Now();
        var wanted = TimeSpan.FromTicks((long)(microseconds * 10));
        while (ThreadClock.Now() - start < wanted)
        {
            // the CPU time is what is asked for
        }
    }

    [Fact(DisplayName = "work whose CPU time follows the text passes the proof")]
    public void Linear_work_passes() =>
        LinearityProof.IsLinear(output, Repeats, Text, (_, n) => SpinFor(n * LinearMicroseconds));

    [Fact(DisplayName = "work whose CPU time follows the square of the text fails the proof")]
    public void Quadratic_work_fails()
    {
        var failure = Assert.ThrowsAny<XunitException>(() => LinearityProof.IsLinear(
            output, Repeats, Text, (_, n) => SpinFor((double)n * n / QuadraticDivisor)));

        Assert.Contains("the work is not linear", failure.Message);
        Assert.Contains("in 3 attempts", failure.Message);
    }

    [Fact(DisplayName = "an assertion that fails inside the work fails the proof with that failure")]
    public void A_failure_in_the_work_comes_out() =>
        Assert.Throws<InvalidOperationException>(() => LinearityProof.IsLinear(
            output, Repeats, Text, (_, _) => throw new InvalidOperationException("planted")));

    [Fact(DisplayName = "work that goes on past the CPU backstop fails the proof at it")]
    public void Work_past_the_backstop_fails()
    {
        var failure = Assert.ThrowsAny<XunitException>(() => LinearityProof.IsLinear(
            output, Repeats, Text, (_, _) => SpinFor(4_000_000), TimeSpan.FromMilliseconds(500)));

        Assert.Contains("no answer within", failure.Message);
        Assert.Contains("s of CPU", failure.Message);
    }

    [Fact(DisplayName = "the clock of the proof is the CPU clock of the thread, found, and not the wall clock")]
    public void The_clock_is_the_cpu_clock()
    {
        Assert.True(OperatingSystem.IsLinux(), "the stages run in Linux containers; the CPU clock is read there");
        var clock = ThreadClock.Own();
        Assert.NotEqual(ThreadClock.None, clock);
        Assert.NotNull(ThreadClock.Of(clock));
        var start = ThreadClock.Now();
        Thread.Sleep(300);
        Assert.True(ThreadClock.Now() - start < TimeSpan.FromMilliseconds(150),
            "a sleeping thread used 150 ms or more of the clock: it is the wall clock");
    }
}
