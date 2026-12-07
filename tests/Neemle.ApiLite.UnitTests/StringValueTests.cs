using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (TL 803 round 1, D7): StringValue reads a regular string literal by its value, so a property name is
// compared as the string it is and not as the characters it was spelt with.
[Trait("Layer", "Unit")]
public sealed class StringValueTests
{
    [Theory(DisplayName = "a regular string literal has the value its escapes spell")]
    [InlineData("\"a\"", "a")]
    [InlineData("\"\"", "")]
    [InlineData("\"A\\n\"", "A\n")]
    [InlineData("\"A\\\"B\"", "A\"B")]
    [InlineData("\"\\\\n\"", "\\n")]
    [InlineData("\"\\'\\0\\a\\b\\f\\r\\t\\v\"", "'\0\a\b\f\r\t\v")]
    [InlineData("\"\\u0058\"", "X")]
    [InlineData("\"\\U0001F600\"", "\U0001F600")]
    [InlineData("\"\\x41\"", "A")]
    [InlineData("\"\\x41B\"", "\u041B")]
    [InlineData("\"\\x41BCd\"", "\u41BCd")]
    public void The_value_follows_the_escapes(string literal, string value) =>
        Assert.Equal(value, StringValue.Of(literal));

    [Fact(DisplayName = "an escape of a lone surrogate keeps the surrogate")]
    public void A_lone_surrogate_is_kept() => Assert.Equal("\ud800", StringValue.Of("\"\\ud800\""));

    [Theory(DisplayName = "a literal that is not a regular string, or holds a bad escape, has no value")]
    [InlineData("@\"x\"")]
    [InlineData("$\"x\"")]
    [InlineData("\"\"\"x\"\"\"")]
    [InlineData("x")]
    [InlineData("\"")]
    [InlineData("\"abc")]
    [InlineData("\"\\q\"")]
    [InlineData("\"\\u12\"")]
    [InlineData("\"\\u12G4\"")]
    [InlineData("\"\\U00110000\"")]
    [InlineData("\"\\x\"")]
    [InlineData("\"a\\\"")]
    public void A_literal_without_a_value_is_null(string literal) => Assert.Null(StringValue.Of(literal));
}
