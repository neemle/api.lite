using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (QA F5 of 4d90753): CountBefore lexed the whole rest of the text for every match (4000 matches took 2.2 s,
// 16000 took 48.7 s), and Declared found the end of a generic or parameter list or of a body by reading on from every
// opener (`x<` and `x(` repeated, 16000 of them: 1.6 s and 0.6 s, quadratic). The time of both follows the length of
// the text. Each row is a hostile shape of 400,000 repetitions; the work runs on its own thread with a deadline, so a
// quadratic implementation fails the row after the deadline instead of hanging the run. The deadline is far above
// what linear work takes in the stage image (a second or less) and far below what quadratic work takes (minutes).
[Trait("Layer", "Unit")]
public sealed class GeneratedTextLinearityTests
{
    private const int Repeats = 400_000;

    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(20);

    private static T Within<T>(Func<T> work)
    {
        var run = Task.Run(work);
        Assert.True(run.Wait(Deadline), $"no answer within {Deadline.TotalSeconds} s: the work is not linear");
        return run.Result;
    }

    private static string Repeated(string unit, string tail = "") =>
        string.Concat(Enumerable.Repeat(unit, Repeats)) + tail;

    [Fact(DisplayName = "CountBefore counts four hundred thousand matches that are each followed by a parenthesis")]
    public void CountBefore_is_linear_when_every_match_counts()
    {
        var text = Repeated("x)");
        Assert.Equal(Repeats, Within(() => GeneratedText.CountBefore(text, "x", ")")));
    }

    [Fact(DisplayName = "CountBefore reads four hundred thousand matches that run into one long word")]
    public void CountBefore_is_linear_when_the_matches_run_together()
    {
        var text = Repeated("x", ")");
        Assert.Equal(1, Within(() => GeneratedText.CountBefore(text, "x", ")")));
    }

    [Fact(DisplayName = "CountBefore reads four hundred thousand matches in the text of an unterminated comment")]
    public void CountBefore_is_linear_in_an_unterminated_comment()
    {
        var text = Repeated("x /* ");
        Assert.Equal(0, Within(() => GeneratedText.CountBefore(text, "x", ")")));
    }

    [Fact(DisplayName = "Declared reads four hundred thousand generic openers that never close")]
    public void Declared_is_linear_for_generic_openers()
    {
        var text = Repeated("x<");
        Assert.Empty(Within(() => GeneratedText.Declared(text, "x").Body));
    }

    [Fact(DisplayName = "Declared reads four hundred thousand parameter openers that never close")]
    public void Declared_is_linear_for_parameter_openers()
    {
        var text = Repeated("x(");
        Assert.Empty(Within(() => GeneratedText.Declared(text, "x").Body));
    }

    [Fact(DisplayName = "Declarations reads two hundred thousand declarations whose bodies never close")]
    public void Declarations_is_linear_for_bodies_that_never_close()
    {
        var text = string.Concat(Enumerable.Repeat("x(){", Repeats / 2));
        Assert.Equal(Repeats / 2, Within(() => GeneratedText.Declarations(text, "x").Count()));
    }

    // The bound that keeps CountBefore linear: layout (white space, a comment) between the needle and its follower is
    // read up to 1000 characters; a follower beyond that is not counted. Generated code has a few characters of it.
    [Theory(DisplayName = "CountBefore reads across layout up to its reach and not beyond")]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(100, 1)]
    [InlineData(1000, 1)]
    [InlineData(1100, 0)]
    [InlineData(5000, 0)]
    public void CountBefore_looks_across_layout_up_to_its_reach(int gap, int expected)
    {
        Assert.Equal(expected, GeneratedText.CountBefore("x" + new string(' ', gap) + ")", "x", ")"));
        Assert.Equal(expected, GeneratedText.CountBefore("x/*" + new string('c', gap) + "*/)", "x", ")"));
    }
}
