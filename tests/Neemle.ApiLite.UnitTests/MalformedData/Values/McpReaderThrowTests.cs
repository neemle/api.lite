using System.Text;
using System.Text.Json;
using Xunit;
using static Neemle.ApiLite.Tests.McpDocuments;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpReaderThrowTests
{
    private static readonly (string Name, Action<JsonElement> Read)[] Readers =
    [
        ("Str", a => McpArgs.Str(a, "a")),
        ("StrNonBlank", a => McpArgs.StrNonBlank(a, "a")),
        ("ValueN", a => McpArgs.ValueN(a, "a")),
        ("TryRefField", a => { Guid? target = null; McpArgs.TryRefField(a, "a", ref target, out _); }),
        ("TryRefArg", a => McpArgs.TryRefArg(a, "a", out _, out _)),
        ("Gid", a => McpArgs.Gid(a, "a")),
        ("GidN", a => McpArgs.GidN(a, "a")),
        ("TryGuid", a => McpArgs.TryGuid(a, "a", out _, out _)),
        ("Int", a => McpArgs.Int(a, "a")),
        ("IntN", a => McpArgs.IntN(a, "a")),
        ("TryClearableInt", a => { int? target = null; McpArgs.TryClearableInt(a, "a", ref target, out _); }),
        ("TryClearableGuid", a => McpArgs.TryClearableGuid(a, "a", out _, out _)),
        ("TryClearableInteger", a => McpArgs.TryClearableInteger(a, "a", out _, out _)),
        ("TryStrictNumericInteger", a => McpArgs.TryStrictNumericInteger(a, "a", out _, out _)),
        ("TryStrictNumericDouble", a => McpArgs.TryStrictNumericDouble(a, "a", out _, out _)),
        ("TryStrSet", a => McpArgs.TryStrSet(a, "a", out _, out _)),
        ("TryScalarMap", a => McpArgs.TryScalarMap(a, "a", out _, out _)),
        ("TryConfiguredMap", a => McpArgs.TryConfiguredMap(a, "a", true, true, out _, out _)),
        ("TryGuidSetIgnoringUnreadable", a => McpArgs.TryGuidSetIgnoringUnreadable(a, "a", out _, out _)),
        ("TryShapeSet", a => McpArgs.TryShapeSet<string>(a, "a", Element, out _, out _)),
        ("TryNullableShapeSet", a => McpArgs.TryNullableShapeSet<string>(a, "a", Element, out _, out _)),
        ("TryDate", a => McpArgs.TryDate(a, "a", out _, out _)),
        ("DblN", a => McpArgs.DblN(a, "a")),
        ("BoolN", a => McpArgs.BoolN(a, "a")),
        ("ArgumentNames", a => _ = McpArgs.ArgumentNames(a).ToList()),
        ("ArgumentKinds", a => _ = McpArgs.ArgumentKinds(a).ToList()),
    ];

    private static bool Element(JsonElement element, string path, out string? value, out string error)
    {
        value = McpArgs.Str(element, "a");
        error = "";
        return true;
    }

    private static IEnumerable<(string Label, byte[] Json)> Documents()
    {
        foreach (var json in new[]
        {
            """{"a":1.5}""", """{"a":3000000000}""", """{"a":1e999}""", """{"a":-1e999}""", """{"a":"NaN"}""",
            """{"a":"abc"}""", """{"a":true}""", """{"a":{}}""", """{"a":[1,null,{},[]]}""",
            """{"a":"\uD800"}""", """{"a":["\uD800"]}""", """{"a":{"k":"\uD800"}}""", """{"a":{"\uD800":1}}""",
            """{"a":[{"a":"\uD800"}]}""", """{"a":[{"\uD800bcdefgh":1}]}""", """{"a":{"k":"v","k":"w"}}""",
            """{"a":1,"\uDC00bcdefgh":1}""", """{"\uDC00bcdefgh":1}""",
        })
            yield return (json, Encoding.UTF8.GetBytes(json));
        yield return ("65 arrays", Encoding.UTF8.GetBytes("{\"a\":" + Arrays(65) + "}"));
        yield return ("65 objects", Encoding.UTF8.GetBytes("{\"a\":" + Objects(65) + "}"));
        yield return ("a list record holding 65 arrays",
            Encoding.UTF8.GetBytes("{\"a\":[{\"a\":" + Arrays(65) + "}]}"));
        yield return ("a value that is not UTF-8", [.. "{\"a\":\""u8, 0xFF, .. "\"}"u8]);
        yield return ("an array of a value that is not UTF-8", [.. "{\"a\":[\""u8, 0xFF, .. "\"]}"u8]);
        yield return ("a name that is not UTF-8", [.. "{\"a\":1,\""u8, 0xFF, .. "bcdefgh\":1}"u8]);
    }

    [Fact(DisplayName = "[SEC][APIL-207 AC11] no public McpArgs reader throws on any JSON value it is given")]
    public void No_reader_throws()
    {
        var thrown = new List<string>();
        foreach (var (label, json) in Documents())
        {
            using var document = JsonDocument.Parse(json, AnyDepth);
            foreach (var (name, read) in Readers)
                if (Record.Exception(() => read(document.RootElement)) is { } error)
                    thrown.Add($"{name} on {label}: {error.GetType().Name}");
        }

        Assert.Equal([], thrown);
    }

    [Theory(DisplayName = "[APIL-207 AC11] IntN reads no number that is not a 32-bit integer, and Int then answers 0")]
    [InlineData("1.5")]
    [InlineData("3000000000")]
    [InlineData("\"abc\"")]
    [InlineData("\"1.5\"")]
    public void An_int_that_cannot_be_read_is_null(string value)
    {
        Assert.Null(McpArgs.IntN(Of(value), "a"));
        Assert.Equal(0, McpArgs.Int(Of(value), "a"));
    }

    [Fact(DisplayName = "[SEC][APIL-207 AC13] ValueN reads a value nested 64 levels and no deeper one")]
    public void A_value_is_read_to_64_levels()
    {
        Assert.Equal(Arrays(64), McpArgs.ValueN(Of(Arrays(64)), "a")?.ToJsonString());
        Assert.Equal(Objects(64), McpArgs.ValueN(Of(Objects(64)), "a")?.ToJsonString());
        Assert.Null(McpArgs.ValueN(Of(Arrays(65)), "a"));
        Assert.Null(McpArgs.ValueN(Of(Objects(65)), "a"));
        Assert.Null(McpArgs.ValueN(Of("\"\\uD800\""), "a"));
    }

    [Theory(DisplayName = "[APIL-207 AC12] DblN reads no number that is not finite")]
    [InlineData("\"NaN\"")]
    [InlineData("\"Infinity\"")]
    [InlineData("\"-Infinity\"")]
    [InlineData("\"1e999\"")]
    [InlineData("1e999")]
    [InlineData("-1e999")]
    public void A_number_that_is_not_finite_is_null(string value) => Assert.Null(McpArgs.DblN(Of(value), "a"));

    [Theory(DisplayName = "[APIL-207 AC11] TryClearableInt refuses a value it cannot read and leaves the target")]
    [InlineData("1.5")]
    [InlineData("3000000000")]
    [InlineData("\"abc\"")]
    [InlineData("true")]
    public void TryClearableInt_refuses_what_it_cannot_read(string value)
    {
        int? target = 7;

        Assert.False(McpArgs.TryClearableInt(Of(value), "a", ref target, out var error));

        Assert.Equal(7, target);
        Assert.StartsWith("a must be a whole number, or an empty string to CLEAR it", error, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[APIL-207 AC11] an ill-formed member beside it does not hide a readable argument")]
    [InlineData("""{"a":7,"\uDC00bcdefgh":1}""")]
    [InlineData("""{"a":1,"a":7,"\uDC00bcdefgh":1}""")]
    [InlineData("""{"\uDC00bcdefgh":1,"a":7}""")]
    [InlineData("""{"a":7,"\uD800":1}""")]
    public void An_ill_formed_name_does_not_hide_a_readable_argument(string json)
    {
        using var document = JsonDocument.Parse(json);

        Assert.Equal(7, McpArgs.IntN(document.RootElement, "a"));
    }

    [Fact(DisplayName = "[APIL-207 AC11] a name that is not valid text is listed, so it is not taken for absent")]
    public void An_ill_formed_name_is_listed()
    {
        using var document = JsonDocument.Parse("""{"\uDC00":1,"b":2}""");

        Assert.Equal(["\uFFFD", "b"], McpArgs.ArgumentNames(document.RootElement));
        Assert.Equal(
            [new("\uFFFD", "number"), new KeyValuePair<string, string>("b", "number")],
            McpArgs.ArgumentKinds(document.RootElement));
    }
}
