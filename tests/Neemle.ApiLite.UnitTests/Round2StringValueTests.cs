// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-11).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2StringValueTests
{
    [Theory]
    [InlineData("\"a\" + \"b\"")]
    [InlineData("\"a\"\"b\"")]
    [InlineData("\"a\"; F(); \"b\"")]
    [InlineData("\"a\nb\"")]
    [InlineData("\"a\rb\"")]
    [InlineData("\"a\r\nb\"")]
    public void Non_literals_have_no_string_value(
        string source)
    {
        Assert.Null(StringValue.Of(source));
    }

    [Theory]
    [InlineData("\"a\\\"b\"", "a\"b")]
    [InlineData("\"a\\nb\"", "a\nb")]
    [InlineData("\"a\\rb\"", "a\rb")]
    public void Escaped_quotes_and_line_endings_remain_valid(
        string source,
        string expected)
    {
        Assert.Equal(expected, StringValue.Of(source));
    }
}
