using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ValidationPatternHelperTests
{
    private static readonly string Hostile = new string('a', 40) + "!";

    [Fact(DisplayName = "[SEC][UC-025] a match that runs out of time returns false and is counted")]
    public void A_timeout_is_a_failed_match_and_is_counted()
    {
        var backtracking = new Regex("(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(1));
        var before = ValidationPattern.TimeoutCount;

        var matched = ValidationPattern.IsMatch(backtracking, Hostile);

        Assert.False(matched);
        Assert.Equal(before + 1, ValidationPattern.TimeoutCount);
    }

    [Theory(DisplayName = "[UC-025] within the time the helper returns the match result and counts nothing")]
    [InlineData("abc", true)]
    [InlineData("xabcx", true)]
    [InlineData("abd", false)]
    public void A_match_in_time_is_the_match_result(string value, bool expected)
    {
        var regex = new Regex("abc", RegexOptions.NonBacktracking, TimeSpan.FromSeconds(30));
        var before = ValidationPattern.TimeoutCount;

        Assert.Equal(expected, ValidationPattern.IsMatch(regex, value));
        Assert.Equal(before, ValidationPattern.TimeoutCount);
    }

    [Theory(DisplayName = "[SEC][UC-025] a value of 1000 characters is matched and a longer one is refused though it "
        + "would match")]
    [InlineData(1000, true)]
    [InlineData(1001, false)]
    public void A_value_is_matched_up_to_the_limit(int length, bool expected)
    {
        var regex = new Regex("^a+$", RegexOptions.NonBacktracking, TimeSpan.FromSeconds(30));

        Assert.Equal(expected, ValidationPattern.IsMatch(regex, new string('a', length)));
    }

    [Fact(DisplayName = "[SEC][UC-025] the expression is not run on a value over the limit")]
    public void The_expression_is_not_run_over_the_limit()
    {
        var backtracking = new Regex("(a+)+$", RegexOptions.None, TimeSpan.FromMilliseconds(1));
        var before = ValidationPattern.TimeoutCount;

        var matched = ValidationPattern.IsMatch(backtracking, new string('a', 1000) + "!");

        Assert.False(matched);
        Assert.Equal(before, ValidationPattern.TimeoutCount);
    }

    [Fact(DisplayName = "[SEC][UC-025] the helper catches the match timeout and no other exception")]
    public void Another_exception_is_not_caught()
    {
        var regex = new Regex("a");

        Assert.Throws<ArgumentNullException>(() => ValidationPattern.IsMatch(regex, null!));
    }
}
