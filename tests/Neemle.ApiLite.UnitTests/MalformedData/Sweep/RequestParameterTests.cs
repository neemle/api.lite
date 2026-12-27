using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequestParameterTests
{
    private static readonly McpToolIndex Spelled = new(
    [
        new McpToolSpec("t.get", "get",
        [
            new McpToolArgumentSpec("id", "string", false, null, SatisfiedBy: ["thingId"]),
            new McpToolArgumentSpec("thingId", "string", false, null, SatisfiedBy: ["id"]),
        ]),
    ]);

    private static McpModernCall Call(string method, string parameters)
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Accept = "text/event-stream";
        using var document = JsonDocument.Parse("{\"params\":" + parameters + "}");
        return new McpModernCall(context, method, "1", document.RootElement.Clone(), new McpCaller(null));
    }

    private static void Invalid(IResult result)
    {
        var content = Assert.IsType<ContentHttpResult>(result);
        Assert.Equal(400, content.StatusCode);
        Assert.Contains("\"code\":-32602", content.ResponseContent, StringComparison.Ordinal);
    }

    private static JsonElement Arguments(string json) => JsonDocument.Parse(json).RootElement;

    [Theory(DisplayName = "[SEC][APIL-208 AC15] malformed subscriptions/listen parameters are refused, not ignored")]
    [InlineData("7")]
    [InlineData("\"none\"")]
    [InlineData("""{"notifications":7}""")]
    [InlineData("""{"notifications":[true]}""")]
    [InlineData("""{"notifications":{"toolsListChanged":"true"}}""")]
    public async Task Malformed_listen_parameters_are_refused(string parameters) => Invalid(
        await McpSubscriptionsListen.HandleAsync(Call(McpSubscriptionsListen.Method, parameters)));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] malformed events/list parameters are refused, not ignored")]
    [InlineData("7")]
    [InlineData("[]")]
    [InlineData("""{"cursor":{}}""")]
    [InlineData("""{"cursor":7}""")]
    public async Task Malformed_list_parameters_are_refused(string parameters) =>
        Invalid(await McpEventsList.HandleAsync(Call(McpEventsList.Method, parameters)));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a parameter is absent, null or of its kind, and sent once")]
    [InlineData("{}", true)]
    [InlineData("""{"cursor":null}""", true)]
    [InlineData("""{"cursor":"a"}""", true)]
    [InlineData("""{"cursor":7}""", false)]
    [InlineData("""{"cursor":"a","cursor":"b"}""", false)]
    public void A_parameter_is_held_to_its_kind(string parameters, bool allowed) =>
        Assert.Equal(allowed, McpRequestParams.Allows(Arguments(parameters), "cursor", out _, JsonValueKind.String));

    [Theory(DisplayName = "[SEC][APIL-208 AC15] a repeated method, id or params._meta is an invalid request and is "
                          + "not routed")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","method":"ping"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"id":2,"method":"ping"}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"ping","params":{"_meta":{},"_meta":{}}}""")]
    [InlineData("""{"jsonrpc":"2.0","method":"ping","method":"ping"}""")]
    public async Task A_repeated_protocol_member_is_refused(string body)
    {
        var context = ContextJsonBodyTests.Request(Encoding.UTF8.GetBytes(body), null).HttpContext;
        var routed = false;

        var result = await McpJsonRpc.ServeAsync(context, (_, _, _) =>
        {
            routed = true;
            return Task.FromResult("{}");
        });

        Assert.False(routed);
        Assert.Equal(
            McpWire.RpcError("null", -32600, "Invalid Request"),
            Assert.IsType<ContentHttpResult>(result).ResponseContent);
    }

    [Theory(DisplayName = "[SEC][APIL-208 AC15] two spellings of one argument that carry different values are refused")]
    [InlineData("""{"id":"a","thingId":"b"}""")]
    [InlineData("""{"thingId":"b","id":"zzz"}""")]
    [InlineData("""{"id":"","thingId":"b"}""")]
    public void Two_spellings_that_differ_are_refused(string arguments) =>
        Assert.StartsWith(
            "Tool 't.get': 'id' (or its alias 'thingId') appears more than once.",
            Spelled.ValidateShape("t.get", Arguments(arguments)), StringComparison.Ordinal);

    [Theory(DisplayName = "[APIL-208 AC15] one spelling, or two that carry the same value, is accepted")]
    [InlineData("{}")]
    [InlineData("""{"id":"a"}""")]
    [InlineData("""{"thingId":"a"}""")]
    [InlineData("""{"id":"a","thingId":"a"}""")]
    [InlineData("""{"id":null,"thingId":"a"}""")]
    [InlineData("""{"id":"a","thingId":null}""")]
    public void One_value_is_accepted(string arguments) =>
        Assert.Null(Spelled.ValidateShape("t.get", Arguments(arguments)));

    [Fact(DisplayName = "[SEC][APIL-208 AC15] a member a list record does not declare is refused naming its path")]
    public void An_undeclared_member_is_refused()
    {
        string[] declared = ["count", "weight"];

        Assert.True(McpArgs.TryDeclaredMembers(Arguments("""{"count":1}"""), "value[0]", declared, out var none));
        Assert.False(McpArgs.TryDeclaredMembers(Arguments("""{"wieght":5}"""), "value[0]", declared, out var error));

        Assert.Equal("", none);
        Assert.StartsWith(
            "Unknown member of value[0]: 'wieght' (did you mean 'weight'?). Declared members: count, weight.", error,
            StringComparison.Ordinal);
    }
}
