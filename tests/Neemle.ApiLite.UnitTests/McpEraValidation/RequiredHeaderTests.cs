using Xunit;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class RequiredHeaderTests
{
    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] a modern POST without Mcp-Method is refused 400 naming it, before "
                          + "authentication, with id null")]
    [InlineData(McpEras.Both)]
    [InlineData(McpEras.Modern)]
    public async Task A_modern_request_without_mcp_method_is_refused(McpEras eras)
    {
        var rig = new EraRig { OmitMcpHeaders = true, Authenticate = _ => null };

        var answer = await rig.RunAsync(eras, ToolsList, [ModernHeader]);

        Assert.Equal(Missing(MethodHeader), Describe(answer));
        Assert.Empty(answer.Served);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] a modern POST of a name-bearing method without Mcp-Name is refused "
                          + "400 naming it")]
    [InlineData("tools/call")]
    [InlineData("resources/read")]
    [InlineData("prompts/get")]
    public async Task A_name_bearing_method_without_mcp_name_is_refused(string method)
    {
        var rig = new EraRig { OmitMcpHeaders = true };
        var body = $$$"""{"jsonrpc":"2.0","id":7,"method":"{{{method}}}","params":{"name":"echo"}}""";

        var answer = await rig.RunAsync(McpEras.Both, body, [ModernHeader, Header(MethodHeader, method)]);

        Assert.Equal(Missing(NameHeader), Describe(answer));
        Assert.Empty(answer.Served);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] with Mcp-Name a name-bearing method is routed; a method that bears no "
                          + "name does not need one, and a stray Mcp-Name does no harm")]
    [InlineData("tools/call", "modern:tools/call:7:caller-1")]
    [InlineData("resources/read", null)]
    [InlineData("prompts/get", null)]
    [InlineData("tools/list", ServedList)]
    public async Task A_complete_set_of_headers_is_routed(string method, string? served)
    {
        var rig = new EraRig { OmitMcpHeaders = true };
        var body = $$$"""{"jsonrpc":"2.0","id":7,"method":"{{{method}}}","params":{"name":"echo"}}""";

        var answer = await rig.RunAsync(
            McpEras.Both, body, [ModernHeader, Header(MethodHeader, method), Header(NameHeader, "echo")]);

        if (served is null) Assert.Equal(404, answer.Status);
        else Assert.Equal([served], answer.Served);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] a request whose body is what marks it modern, with no "
                          + "MCP-Protocol-Version header (or one that is not the modern version), is refused 400 naming "
                          + "the header after authentication, with the id of the request")]
    [InlineData(null)]
    [InlineData("2025-11-25")]
    [InlineData("2025-06-18")]
    public async Task A_meta_marked_request_needs_the_version_header(string? header)
    {
        var rig = new EraRig();

        var both = await rig.RunAsync(
            McpEras.Both, MetaBody("tools/list", Modern), header is null ? null : [Header(VersionHeader, header)]);
        var modernOnly = await rig.RunAsync(
            McpEras.Modern, MetaBody("tools/list", Modern), header is null ? null : [Header(VersionHeader, header)]);

        Assert.Equal(Missing(VersionHeader, "7"), Describe(both));
        Assert.Equal(Missing(VersionHeader, "7"), Describe(modernOnly));
        Assert.Empty(both.Served.Concat(modernOnly.Served));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] a meta-marked request without the version header, from an "
                        + "unauthenticated caller, is refused 401 and its body is not read")]
    public async Task A_meta_marked_request_is_authenticated_before_its_headers_are_judged()
    {
        var rig = new EraRig { Authenticate = _ => null };
        var body = new CountingStream();

        var answer = await rig.RunAsync(McpEras.Both, MetaBody("tools/list", Modern), requestBody: body);

        Assert.Equal(401, answer.Status);
        Assert.Equal(0, body.Reads);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] Accept is no required header: a modern request with no Accept, with "
                          + "application/json only, with text/event-stream only or with anything else is answered normally")]
    [InlineData(null)]
    [InlineData("application/json")]
    [InlineData("text/event-stream")]
    [InlineData("application/json, text/event-stream")]
    [InlineData("image/png")]
    public async Task Accept_is_never_required(string? accept)
    {
        var headers = new List<(string Name, string[] Values)> { ModernHeader };
        if (accept is not null) headers.Add(("Accept", [accept]));

        var answer = await new EraRig().RunAsync(McpEras.Both, ToolsList, headers);

        Assert.Equal(200, answer.Status);
        Assert.Equal([ServedList], answer.Served);
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] an empty Mcp-Method or Mcp-Name is refused 400 naming it; one with "
                          + "a comma is one value that matches nothing: nothing is split")]
    [InlineData(MethodHeader, "", true)]
    [InlineData(NameHeader, "", true)]
    [InlineData(MethodHeader, "tools/call,tools/call", false)]
    [InlineData(NameHeader, "echo,echo", false)]
    public async Task A_header_that_is_not_one_value_is_refused(string header, string value, bool missing)
    {
        var rig = new EraRig { OmitMcpHeaders = true };
        var headers = new List<(string Name, string[] Values)>
        {
            ModernHeader, Header(MethodHeader, "tools/call"), Header(NameHeader, "echo"),
        };
        headers.RemoveAll(h => h.Name == header);
        headers.Add(Header(header, value));

        var answer = await rig.RunAsync(McpEras.Both, ToolsCall, headers);

        Assert.Equal(missing ? Missing(header) : Mismatch(header), Describe(answer));
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] Mcp-Method and Mcp-Name sent on two lines are refused 400 naming the "
                          + "header")]
    [InlineData(MethodHeader)]
    [InlineData(NameHeader)]
    public async Task A_repeated_header_line_is_refused(string header)
    {
        var rig = new EraRig { OmitMcpHeaders = true };
        var headers = new List<(string Name, string[] Values)>
        {
            ModernHeader, Header(MethodHeader, "tools/call"), Header(NameHeader, "echo"),
        };
        headers.RemoveAll(h => h.Name == header);
        headers.Add(Header(header, header == MethodHeader ? "tools/call" : "echo", header == MethodHeader ? "tools/call" : "echo"));

        var answer = await rig.RunAsync(McpEras.Both, ToolsCall, headers);

        Assert.Equal(Missing(header), Describe(answer));
    }
}
