// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-09).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2WriterStatementTests
{
    [Fact]
    public void Uninvoked_expression_lambda_is_not_a_write()
    {
        const string source = """
System.Action deferred =
    () => w.WritePropertyName("Ghost");

w.WritePropertyName("Actual");
""";

        var writer = new JsonLiteWriters.Writer(
            "w", GeneratedText.Code(source));

        Assert.False(writer.Writes("Ghost"));
        Assert.True(writer.Writes("Actual"));
    }
}
