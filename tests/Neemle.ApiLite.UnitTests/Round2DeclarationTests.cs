// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-03).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using System.Linq;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2DeclarationTests
{
    [Theory]
    [InlineData("var x = new M(42) { Value = 123 };")]
    [InlineData("var x = new M<int>(42) { Value = 123 };")]
    public void Object_initializer_is_not_a_method(
        string source)
    {
        Assert.Empty(
            GeneratedText.Declarations(
                source, "M", exact: true));

        Assert.Empty(
            GeneratedText.Method(
                source, "M", exact: true));
    }

    [Fact]
    public void Object_creation_cannot_hide_a_later_method()
    {
        const string source = """
void Other()
{
    var value = new M<int>(42)
    {
        Value = 123
    };
}

void M<T>(T value)
{
    Actual();
}
""";

        var body = GeneratedText.Method(
            source, "M", exact: true);

        Assert.Equal(
            new[] { "Actual", "(", ")", ";" },
            body.Select(t => t.Text).ToArray());
    }

    [Fact]
    public void Empty_initializer_is_not_an_empty_method()
    {
        const string source =
            "var y = new M<int>(42) { };";

        Assert.Empty(
            GeneratedText.Declarations(
                source, "M", exact: true));
    }
}
