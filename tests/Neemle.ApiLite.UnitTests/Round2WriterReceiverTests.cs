// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-08).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2WriterReceiverTests
{
    [Theory]
    [InlineData("global::w")]
    [InlineData("Alias::w")]
    public void Alias_qualified_name_is_not_the_parameter(
        string receiver)
    {
        var body = GeneratedText.Code(
            receiver + ".WritePropertyName(\"Ghost\");");

        var writer = new JsonLiteWriters.Writer(
            "w", body);

        Assert.False(writer.Writes("Ghost"));
    }

    [Fact]
    public void Decoy_receiver_does_not_hide_missing_write()
    {
        const string source = """
global::w.WritePropertyName("Required");
w.WritePropertyName("Other");
""";

        var writer = new JsonLiteWriters.Writer(
            "w", GeneratedText.Code(source));

        Assert.False(writer.Writes("Required"));
        Assert.True(writer.Writes("Other"));
    }
}
