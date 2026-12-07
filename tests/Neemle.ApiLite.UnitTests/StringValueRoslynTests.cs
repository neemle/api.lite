using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (QA F1, audit F2): StringValue reads a regular string literal the way C# does. The audit found that an
// eight-digit \U escape of 0x80000000 and above went negative and was cut to a char ("\UFFFFFFFF" read as U+FFFF,
// "\U80000041" as 'A'); C# refuses both. Every row below is held against the value Roslyn itself gives the literal.
[Trait("Layer", "Unit")]
public sealed class StringValueRoslynTests
{
    private static string? RoslynValue(string literal)
    {
        var tree = CSharpSyntaxTree.ParseText("class C { string s = " + literal + "; }");
        if (tree.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error)) return null;
        var node = tree.GetRoot().DescendantNodes().OfType<LiteralExpressionSyntax>().Single();
        return (string?)node.Token.Value;
    }

    [Theory(DisplayName = "an eight-digit \\U escape above U+10FFFF has no value, whatever its top bit")]
    [InlineData("\"\\U00110000\"")]
    [InlineData("\"\\U7FFFFFFF\"")]
    [InlineData("\"\\U80000000\"")]
    [InlineData("\"\\U80000041\"")]
    [InlineData("\"\\UDFFF0000\"")]
    [InlineData("\"\\UFFFF0041\"")]
    [InlineData("\"\\UFFFFFFFF\"")]
    [InlineData("\"a\\UFFFFFFFFb\"")]
    public void A_code_point_above_the_range_has_no_value(string literal)
    {
        Assert.Null(RoslynValue(literal));
        Assert.Null(StringValue.Of(literal));
    }

    // The value is given as its UTF-16 code units in hex: an attribute argument cannot carry a lone surrogate.
    [Theory(DisplayName = "a \\U escape of a surrogate or of the last code point has the value C# gives it")]
    [InlineData("\"\\U0000D800\"", "D800")]
    [InlineData("\"\\U0000DBFF\"", "DBFF")]
    [InlineData("\"\\U0000DC00\"", "DC00")]
    [InlineData("\"\\U0000DFFF\"", "DFFF")]
    [InlineData("\"\\U0010FFFF\"", "DBFF DFFF")]
    [InlineData("\"\\U00010000\"", "D800 DC00")]
    [InlineData("\"\\U0000FFFF\"", "FFFF")]
    public void A_surrogate_escape_keeps_its_code_unit(string literal, string codeUnits)
    {
        var value = string.Concat(codeUnits.Split(' ').Select(unit => (char)Convert.ToUInt16(unit, 16)));
        Assert.Equal(value, RoslynValue(literal));
        Assert.Equal(value, StringValue.Of(literal));
    }

    [Fact(DisplayName = "every \\u, \\U and \\x escape of every digit count reads as Roslyn reads it")]
    public void The_numeric_escapes_agree_with_the_compiler()
    {
        var differing = new List<string>();
        foreach (var literal in NumericEscapes())
        {
            if (StringValue.Of(literal) != RoslynValue(literal)) differing.Add(literal);
        }

        Assert.Empty(differing);
    }

    // Each escape letter with 0 to 9 digits of the shapes all-c, c-then-zeros and zeros-then-c, for the digits that sit
    // on a boundary (0, 1, 7, 8, 9, A, D, F), alone and between two plain characters.
    private static IEnumerable<string> NumericEscapes()
    {
        foreach (var letter in "uUx")
        {
            foreach (var count in Enumerable.Range(0, 10))
            {
                foreach (var digits in Shapes(count))
                {
                    yield return "\"\\" + letter + digits + "\"";
                    yield return "\"a\\" + letter + digits + "z0\"";
                }
            }
        }
    }

    private static IEnumerable<string> Shapes(int count)
    {
        foreach (var c in "01789ADF")
        {
            yield return new string(c, count);
            yield return count == 0 ? "" : c + new string('0', count - 1);
            yield return count == 0 ? "" : new string('0', count - 1) + c;
        }
    }
}
