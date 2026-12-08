// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-04).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using System.Linq;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2DeclaredNamesTests
{
    [Theory]
    [InlineData("if (ready) { }", "if")]
    [InlineData("while (ready) { }", "while")]
    [InlineData("Action a = () => Run();", "=")]
    [InlineData("var x = new M(1) { };", "M")]
    public void Non_declarations_are_not_declared_names(
        string source,
        string candidate)
    {
        var code = GeneratedText.Code(source);
        var at = code.FindIndex(t => t.Text == candidate);

        Assert.True(at >= 0);
        Assert.False(
            GeneratedText.IsDeclaration(code, at));

        Assert.DoesNotContain(
            at,
            GeneratedText.DeclaredNames(code));
    }

    [Fact]
    public void Declared_names_contains_only_declarations()
    {
        const string source = """
void M()
{
    if (ready) { }
    while (ready) { }

    System.Action a = () => Run();

    void Local()
    {
        Actual();
    }
}
""";

        var code = GeneratedText.Code(source);

        var names = GeneratedText.DeclaredNames(code)
            .OrderBy(i => i)
            .Select(i => code[i].Text)
            .ToArray();

        Assert.Equal(
            new[] { "M", "Local" },
            names);
    }
}
