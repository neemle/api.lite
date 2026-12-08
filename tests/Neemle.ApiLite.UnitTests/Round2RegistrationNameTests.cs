// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-05).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2RegistrationNameTests
{
    private const string Type = "global::Wire.D";

    [Theory]
    [InlineData("null")]
    [InlineData("default")]
    [InlineData("true")]
    [InlineData("false")]
    public void Registration_requires_two_plain_names(
        string reader)
    {
        var source = $$"""
class C
{
    static void Register()
    {
        global::Neemle.JsonLite.JsonCodec<
            global::Wire.D>.Register(W, {{reader}});
    }

    static void W(
        global::System.Text.Json.Utf8JsonWriter w,
        global::Wire.D value)
    {
        w.WritePropertyName("Ghost");
    }
}
""";

        var writer = JsonLiteWriters.Of(source, Type);

        Assert.True(writer.Empty);
    }
}
