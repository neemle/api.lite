using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

// APIL-60 (QA F5 of 4d90753, QA F1 of ebe6ba9): CountBefore lexed the whole rest of the text for every match (4000
// matches took 2.2 s, 16000 took 48.7 s), and Declared found the end of a generic or parameter list or of a body by
// reading on from every opener (`x<` and `x(` repeated, 16000 of them: 1.6 s and 0.6 s, quadratic). The time of both
// follows the length of the text. Each row is a hostile shape; LinearityProof runs it on n and on 4n repetitions and
// compares the two CPU times, so the proof does not depend on how busy the host is (its comment says why a deadline
// on one big run did not hold in the unit stage). 100,000 repetitions (400,000 for the larger text) tell
// linear from quadratic with a wide margin: quadratic work at 16,000 already took 34-49 s.
[Trait("Layer", "Unit")]
public sealed class GeneratedTextLinearityTests(ITestOutputHelper output)
{
    private const int Repeats = 100_000;

    // Every match of `x\n#` reads a window of preprocessor directives to the end of its reach (about 3,000 characters
    // lexed per match, about a millisecond of CPU), so the same count of repetitions costs far more than the others.
    private const int DirectiveRepeats = 1_000;

    // The same for a match in the text of an unterminated comment (the comment runs to the end of the window read), and
    // for a declaration (a body, a parameter list and a name are tokens of their own).
    private const int CommentRepeats = 20_000;

    private const int DeclarationRepeats = 25_000;

    private static Func<int, string> Repeated(string unit, string tail = "") =>
        n => string.Concat(Enumerable.Repeat(unit, n)) + tail;

    [Fact(DisplayName = "CountBefore counts many matches that are each followed by a parenthesis in linear time")]
    public void CountBefore_is_linear_when_every_match_counts() =>
        LinearityProof.IsLinear(output, Repeats, Repeated("x)"),
            (text, n) => Assert.Equal(n, GeneratedText.CountBefore(text, "x", ")")));

    [Fact(DisplayName = "CountBefore reads many matches that run into one long word in linear time")]
    public void CountBefore_is_linear_when_the_matches_run_together() =>
        LinearityProof.IsLinear(output, Repeats, Repeated("x", ")"),
            (text, _) => Assert.Equal(1, GeneratedText.CountBefore(text, "x", ")")));

    [Fact(DisplayName = "CountBefore reads many matches in the text of an unterminated comment in linear time")]
    public void CountBefore_is_linear_in_an_unterminated_comment() =>
        LinearityProof.IsLinear(output, CommentRepeats, Repeated("x /* "),
            (text, _) => Assert.Equal(0, GeneratedText.CountBefore(text, "x", ")")));

    [Fact(DisplayName = "CountBefore reads many matches that are each followed by directives in linear time")]
    public void CountBefore_is_linear_when_every_match_is_followed_by_directives() =>
        LinearityProof.IsLinear(output, DirectiveRepeats, Repeated("x\n#"),
            (text, _) => Assert.Equal(0, GeneratedText.CountBefore(text, "x", ")")));

    [Fact(DisplayName = "Declared reads many generic openers that never close in linear time")]
    public void Declared_is_linear_for_generic_openers() =>
        LinearityProof.IsLinear(output, Repeats, Repeated("x<"),
            (text, _) => Assert.Empty(GeneratedText.Declared(text, "x").Body));

    [Fact(DisplayName = "Declared reads many parameter openers that never close in linear time")]
    public void Declared_is_linear_for_parameter_openers() =>
        LinearityProof.IsLinear(output, Repeats, Repeated("x("),
            (text, _) => Assert.Empty(GeneratedText.Declared(text, "x").Body));

    [Fact(DisplayName = "Declarations reads many declarations whose bodies never close in linear time")]
    public void Declarations_is_linear_for_bodies_that_never_close() =>
        LinearityProof.IsLinear(output, DeclarationRepeats, Repeated("x(){"),
            (text, n) => Assert.Equal(n, GeneratedText.Declarations(text, "x").Count()));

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
