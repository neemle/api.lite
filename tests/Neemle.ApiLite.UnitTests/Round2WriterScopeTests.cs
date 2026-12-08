// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-06).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2WriterScopeTests
{
    private const string Type = "global::Wire.D";

    [Fact]
    public void Writer_must_belong_to_the_registration_scope()
    {
        const string source = """
class Decoy
{
    static void W(
        global::System.Text.Json.Utf8JsonWriter w,
        global::Wire.D value)
    {
        w.WritePropertyName("Ghost");
    }
}

class Actual
{
    static void Register()
    {
        global::Neemle.JsonLite.JsonCodec<
            global::Wire.D>.Register(W, R);
    }

    static void W(
        global::System.Text.Json.Utf8JsonWriter w,
        global::Wire.D value)
    {
        w.WritePropertyName("Actual");
    }
}
""";

        var writer = JsonLiteWriters.Of(source, Type);

        Assert.False(writer.Empty);
        Assert.False(writer.Writes("Ghost"));
        Assert.True(writer.Writes("Actual"));
        Assert.Equal(new[] { "Actual" }, writer.Names());
    }
}
