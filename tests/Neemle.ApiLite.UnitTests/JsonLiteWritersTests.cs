using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (section 803 round 3, T01 and T02): the helper the slot tests read the codec with. The writer of a type is
// the one the codec registers for it, found by its exact name; a member is written by any WritePropertyName call,
// whatever the call is made on.
[Trait("Layer", "Unit")]
public sealed class JsonLiteWritersTests
{
    private const string Codec = """
        class C
        {
            static void Register()
            {
                global::Neemle.JsonLite.JsonCodec<global::Wire.D>.Register(W_Wire_D_1, R_Wire_D_1);
                global::Neemle.JsonLite.JsonCodec<global::Wire.E>.Register(W_Wire_E_2, R_Wire_E_2);
            }
            static void W_Wire_D_10(W w, global::Wire.D v) { w.WritePropertyName("Prefixed"); }
            static void W_Wire_D_1(W w, global::Wire.D v)
            {
                w.WritePropertyName("A"); sink.WritePropertyName("B"); Log("C"); x.WritePropertyName(name);
                // w.WritePropertyName("D");
                W_Wire_D_10(w, v);
            }
            static void W_Wire_E_2(W w, global::Wire.E v) { w.WritePropertyName("OfE"); }
        }
        """;

    [Fact(DisplayName = "the writer of a type is the one registered for it, by its exact name, not a name that "
                        + "starts the same")]
    public void The_writer_is_found_through_its_registration()
    {
        Assert.Equal(["A", "B"], JsonLiteWriters.Names(JsonLiteWriters.Of(Codec, "global::Wire.D")));
        Assert.Equal(["OfE"], JsonLiteWriters.Names(JsonLiteWriters.Of(Codec, "global::Wire.E")));
    }

    [Fact(DisplayName = "a type the codec does not register, or registers twice, has no writer")]
    public void An_unregistered_or_ambiguous_type_has_no_writer()
    {
        var twice = Codec.Replace("W_Wire_E_2, R_Wire_E_2", "W_Wire_D_1, R_Wire_D_1")
            .Replace("JsonCodec<global::Wire.E>", "JsonCodec<global::Wire.D>");

        var undeclared = Codec.Replace("static void W_Wire_E_2", "static void Other");

        Assert.Empty(JsonLiteWriters.Of(Codec, "global::Wire.F"));
        Assert.Empty(JsonLiteWriters.Of(twice, "global::Wire.D"));
        Assert.Empty(JsonLiteWriters.Of(undeclared, "global::Wire.E"));
    }

    [Fact(DisplayName = "a name counts only as the string argument of a WritePropertyName call, on any receiver")]
    public void A_name_is_the_argument_of_a_call()
    {
        var body = GeneratedText.Code("a.WritePropertyName(\"X\"); b.c.WritePropertyName(\"Y\"); f(\"Z\"); "
            + "WritePropertyName(n); // WritePropertyName(\"W\")\n WritePropertyName(\"V\" + 1);");

        Assert.Equal(["X", "Y"], JsonLiteWriters.Names(body));
    }
}
