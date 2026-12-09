using System.Text;
using Xunit;
using Xunit.Sdk;

namespace Neemle.ApiLite.Tests;

public sealed class GoldenJsonTests
{
    private const string Golden = """{"a":1,"b":2}""";

    [Fact(DisplayName = "[APIL-172] byte-exact: identical bytes pass, as a string and as bytes")]
    public void Identical_bytes_pass()
    {
        GoldenJson.AssertByteExact(Golden, Golden);
        GoldenJson.AssertByteExact(Golden, Encoding.UTF8.GetBytes(Golden));
    }

    [Fact(DisplayName = "[APIL-172] byte-exact: a whitespace-only difference FAILS and names the first offset")]
    public void A_whitespace_only_difference_fails_the_byte_exact_helper()
    {
        var failure = Assert.Throws<XunitException>(() => GoldenJson.AssertByteExact(Golden, """{ "a":1,"b":2}"""));

        Assert.Contains("byte-exact", failure.Message, StringComparison.Ordinal);
        Assert.Contains("first differing byte offset 1 ", failure.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-172] byte-exact: a different value names the offset of that byte")]
    public void A_different_value_names_its_offset()
    {
        var failure = Assert.Throws<XunitException>(() => GoldenJson.AssertByteExact(Golden, """{"a":1,"b":3}"""));

        Assert.Contains("first differing byte offset 11 ", failure.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-172] byte-exact: the offset counts UTF-8 bytes, not characters")]
    public void The_offset_counts_bytes()
    {
        var failure = Assert.Throws<XunitException>(
            () => GoldenJson.AssertByteExact("""{"é":1,"b":2}""", """{"é":1,"b":3}"""));

        Assert.Contains("first differing byte offset 12 ", failure.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-172] byte-exact: a longer or a shorter actual differs at the end of the shorter")]
    public void A_length_difference_names_the_end_of_the_shorter()
    {
        var longer = Assert.Throws<XunitException>(() => GoldenJson.AssertByteExact(Golden, Golden + "\n"));
        var shorter = Assert.Throws<XunitException>(() => GoldenJson.AssertByteExact(Golden, Golden[..^3]));

        Assert.Contains("first differing byte offset 13 ", longer.Message, StringComparison.Ordinal);
        Assert.Contains("actual 14 bytes", longer.Message, StringComparison.Ordinal);
        Assert.Contains("first differing byte offset 10 ", shorter.Message, StringComparison.Ordinal);
        Assert.Contains("actual 10 bytes", shorter.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-172] semantic: documents that differ only in whitespace between tokens are equal")]
    public void Semantic_comparison_ignores_whitespace_between_tokens()
    {
        GoldenJson.AssertSemanticEqual(Golden, "{\n  \"a\" : 1,\r\n  \"b\" : 2\n}");
        GoldenJson.AssertSemanticEqual("""{"a":"x y"}""", """{ "a" : "x y" }""");
    }

    [Fact(DisplayName = "[APIL-172] semantic: the same members in another order are NOT equal")]
    public void Semantic_comparison_is_member_order_sensitive()
    {
        var failure = Assert.Throws<XunitException>(
            () => GoldenJson.AssertSemanticEqual("""{"a":1,"b":2}""", """{"b":2,"a":1}"""));

        Assert.Contains("semantic", failure.Message, StringComparison.Ordinal);
        Assert.Contains("first differing byte offset 2 ", failure.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-172] semantic: whitespace inside a string and a different value are NOT equal")]
    public void Semantic_comparison_keeps_string_content_and_values()
    {
        var inside = Assert.Throws<XunitException>(
            () => GoldenJson.AssertSemanticEqual("""{"a":"x y"}""", """{"a":"x  y"}"""));
        var value = Assert.Throws<XunitException>(
            () => GoldenJson.AssertSemanticEqual("""{"a":[1,2,3]}""", """{"a": [1, 2, 4]}"""));

        Assert.Contains("semantic", inside.Message, StringComparison.Ordinal);
        Assert.Contains("first differing byte offset 8 ", inside.Message, StringComparison.Ordinal);
        Assert.Contains("semantic", value.Message, StringComparison.Ordinal);
        Assert.Contains("first differing byte offset 10 ", value.Message, StringComparison.Ordinal);
    }
}
