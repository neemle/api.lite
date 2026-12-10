using Xunit;

namespace Neemle.ApiLite.Tests;

// The resultType writer of the modern tools/call: it splices one member in front of the others of a result object and
// changes no other byte.
[Trait("Layer", "Unit")]
public sealed class ToolsCallResultTypeTests
{
    private const string Lead = """{"jsonrpc":"2.0","id":3.50,"result":{""";

    // Escapes (an escaped solidus, a non-ASCII escape, an escaped quote and backslash, an escaped property name),
    // numbers as written (3.50, 1.0e2, 12345678901234567890), a nested member that is itself named result and one named
    // resultType, and whitespace between members: none of it may move.
    private const string Members = """
        "isError":true, "content":[{"type":"text","text":"a\u2014 b \/ \"q\" c \\"}],
        "na\u006De":1.0e2,"structuredContent":{"n":3.50,"big":12345678901234567890,"result":{"x":[1,2]},"resultType":"inner"}}}
        """;

    [Fact(DisplayName = "[APIL-163] AC1 resultType complete is inserted first in the result and every other byte stays, "
                        + "escapes, number spellings and whitespace included")]
    public void The_member_is_spliced_in_front_and_no_other_byte_moves()
    {
        var answer = Lead + Members;

        var written = McpModernToolsCall.WithResultType(answer);

        Assert.Equal(Lead + "\"resultType\":\"complete\"," + Members, written);
    }

    [Fact(DisplayName = "[APIL-163] AC1 a result with no member becomes exactly the resultType member")]
    public void An_empty_result_becomes_the_one_member()
    {
        Assert.Equal(
            """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete"}}""",
            McpModernToolsCall.WithResultType("""{"jsonrpc":"2.0","id":1,"result":{}}"""));
    }

    [Fact(DisplayName = "[APIL-163] AC1 the result is found after other members, whatever they hold")]
    public void The_result_is_found_after_other_members()
    {
        Assert.Equal(
            """{"extra":[1,{"result":2}],"jsonrpc":"2.0","result":{"resultType":"complete","a":1}}""",
            McpModernToolsCall.WithResultType("""{"extra":[1,{"result":2}],"jsonrpc":"2.0","result":{"a":1}}"""));
    }

    // The envelope and the result are two levels, structuredContent is the first of its own levels: a result nested this
    // deep is a valid answer the legacy path serves, so the modern path must lead it with resultType too (the reader's
    // default depth limit is 64).
    [Theory(DisplayName = "[APIL-163] AC1 a result whose structuredContent is nested 62, 63, 64, 65, 200 and 5000 objects "
                          + "deep still gets resultType first, and nothing else moves")]
    [InlineData(62)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(65)]
    [InlineData(200)]
    [InlineData(5000)]
    public void A_deeply_nested_result_still_leads_with_resultType(int depth)
    {
        var nested = string.Concat(Enumerable.Repeat("{\"n\":", depth - 1)) + "{}" + new string('}', depth - 1);
        var rest = "\"content\":[],\"structuredContent\":" + nested + "}}";

        var written = McpModernToolsCall.WithResultType(Lead + rest);

        Assert.Equal(Lead + "\"resultType\":\"complete\"," + rest, written);
    }

    [Theory(DisplayName = "[APIL-163] AC1 an answer that is no result object is returned as it is: an error envelope, a "
                          + "result that is not an object, no result, no object, not JSON, a half object")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"error":{"code":-32602,"message":"Unknown tool: x"}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"result":[1]}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"result":5}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1}""")]
    [InlineData("""[{"result":{}}]""")]
    [InlineData("not json")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"result":{"a":""")]
    [InlineData("")]
    public void An_answer_that_is_no_result_object_is_returned_as_it_is(string answer)
    {
        Assert.Same(answer, McpModernToolsCall.WithResultType(answer));
    }

    [Fact(DisplayName = "[APIL-163] AC1 a result that already names resultType keeps its own value and gets no second member")]
    public void A_result_that_names_resultType_is_not_duplicated()
    {
        const string answer = """{"jsonrpc":"2.0","id":1,"result":{"content":[],"resultType":"input_required"}}""";

        Assert.Same(answer, McpModernToolsCall.WithResultType(answer));
    }
}
