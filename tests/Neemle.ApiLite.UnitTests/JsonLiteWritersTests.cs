using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 (section 803 rounds 3 and 4, T01 to T05): the helper the slot tests read the codec with. The writer of a type
// is the one the codec registers for it with two plain names, declared as a writer of that type, found by its exact
// name; a member is written by a call of the writer's own parameter, and counted as present by any WritePropertyName
// call with a plain string, on any receiver; a call whose argument cannot be read as a plain string throws.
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
            static void W_Wire_D_10(global::System.Text.Json.Utf8JsonWriter w, global::Wire.D v)
            {
                w.WritePropertyName("Prefixed");
            }
            static void W_Wire_D_1(global::System.Text.Json.Utf8JsonWriter w, global::Wire.D v)
            {
                w.WritePropertyName("A"); sink.WritePropertyName("B"); Log("C");
                // w.WritePropertyName("D");
                W_Wire_D_10(w, v);
            }
            static void W_Wire_E_2(global::System.Text.Json.Utf8JsonWriter w, global::Wire.E v)
            {
                w.WritePropertyName("OfE");
            }
        }
        """;

    [Fact(DisplayName = "the writer of a type is the one registered for it, by its exact name, not a name that "
                        + "starts the same")]
    public void The_writer_is_found_through_its_registration()
    {
        var d = JsonLiteWriters.Of(Codec, "global::Wire.D");

        Assert.Equal(["A", "B"], d.Names());
        Assert.Equal("w", d.Parameter);
        Assert.Equal(["OfE"], JsonLiteWriters.Of(Codec, "global::Wire.E").Names());
    }

    [Fact(DisplayName = "a member is written only by a statement on the writer's own parameter, however many calls "
                        + "on other receivers name it")]
    public void A_write_is_a_call_of_the_writer_parameter()
    {
        var d = JsonLiteWriters.Of(Codec, "global::Wire.D");

        Assert.True(d.Writes("A"));
        Assert.False(d.Writes("B"));
        Assert.Contains("B", d.Names());
        Assert.False(d.Writes("D"));
    }

    [Theory(DisplayName = "a type the codec does not register, registers twice or with anything but two plain names, "
                          + "or declares with another type, or a truncated registration, has no writer")]
    [InlineData("global::Wire.F", "")]
    [InlineData("global::Wire.D", "twice")]
    [InlineData("global::Wire.E", "undeclared")]
    [InlineData("global::Wire.E", "wrongType")]
    [InlineData("global::Wire.E", "call")]
    [InlineData("global::Wire.E", "plus")]
    [InlineData("global::Wire.E", "reader")]
    [InlineData("global::Wire.E", "extra")]
    [InlineData("global::Wire.E", "truncated")]
    public void An_unregistered_or_ambiguous_type_has_no_writer(string type, string defect)
    {
        var text = defect switch
        {
            "twice" => Codec.Replace("W_Wire_E_2, R_Wire_E_2", "W_Wire_D_1, R_Wire_D_1")
                .Replace("JsonCodec<global::Wire.E>", "JsonCodec<global::Wire.D>"),
            "undeclared" => Codec.Replace("static void W_Wire_E_2", "static void Other"),
            "wrongType" => Codec.Replace("global::Wire.E v", "global::Wire.D v"),
            "call" => Codec.Replace("Register(W_Wire_E_2, R_Wire_E_2)", "Register(Pick(W_Wire_E_2), R_Wire_E_2)"),
            "plus" => Codec.Replace("Register(W_Wire_E_2, R_Wire_E_2)", "Register(W_Wire_E_2 + x, R_Wire_E_2)"),
            "reader" => Codec.Replace("Register(W_Wire_E_2, R_Wire_E_2)", "Register(W_Wire_E_2, \"x\")"),
            "extra" => Codec.Replace("global::Wire.E v)", "global::Wire.E v, int extra)"),
            "truncated" => Codec[..(Codec.IndexOf("Register(W_Wire_E_2", StringComparison.Ordinal) + 12)],
            _ => Codec,
        };

        Assert.True(JsonLiteWriters.Of(text, type).Empty);
    }

    [Fact(DisplayName = "a name counts only as the string argument of a WritePropertyName call, on any receiver")]
    public void A_name_is_the_argument_of_a_call()
    {
        var body = GeneratedText.Code("a.WritePropertyName(\"X\"); b.c.WritePropertyName(\"Y\"); f(\"Z\"); "
            + "// WritePropertyName(\"W\")\n");

        Assert.Equal(["X", "Y"], JsonLiteWriters.Names(body));
    }

    [Theory(DisplayName = "a WritePropertyName call whose argument is not one plain string cannot be read and throws")]
    [InlineData("w.WritePropertyName(n);")]
    [InlineData("w.WritePropertyName(\"V\" + 1);")]
    [InlineData("w.WritePropertyName(\"\\u0058\");")]
    [InlineData("w.WritePropertyName(@\"X\");")]
    [InlineData("w.WritePropertyName($\"X\");")]
    [InlineData("w.WritePropertyName(\"\"\"X\"\"\");")]
    [InlineData("w.WritePropertyName(")]
    public void An_unreadable_name_throws(string call) =>
        Assert.Throws<InvalidOperationException>(() => JsonLiteWriters.Names(GeneratedText.Code(call)));
}
