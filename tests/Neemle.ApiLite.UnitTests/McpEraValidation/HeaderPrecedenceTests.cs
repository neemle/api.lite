using Xunit;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

// AC7: a request that fails several checks at once is answered by the fixed order of record: Origin 403, the version
// in the header -32022, the missing required header 400, authentication 401, 415, the body read once, the version in
// _meta -32022, the mismatch -32020, the routing.
[Trait("Layer", "Unit")]
public sealed class HeaderPrecedenceTests
{
    private const string BadOrigin = "http://evil.test";
    private const string Newer = "2099-01-01";

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a bad Origin and a newer version answer 403")]
    public async Task A_bad_origin_precedes_a_newer_version()
    {
        var rig = new EraRig { Scheme = "http", Host = "example.test:5000" };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [Header(VersionHeader, Newer), Header("Origin", BadOrigin)]);

        Assert.Equal(Forbidden, Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a bad Origin and a missing header answer 403")]
    public async Task A_bad_origin_precedes_a_missing_header()
    {
        var rig = new EraRig { OmitMcpHeaders = true, Scheme = "http", Host = "example.test:5000" };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [ModernHeader, Header("Origin", BadOrigin)]);

        Assert.Equal(Forbidden, Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a bad Origin and no authentication answer 403")]
    public async Task A_bad_origin_precedes_authentication()
    {
        var rig = new EraRig { Authenticate = _ => null, Scheme = "http", Host = "example.test:5000" };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [ModernHeader, Header("Origin", BadOrigin)]);

        Assert.Equal(Forbidden, Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a newer version in the header and a missing Mcp-Method answer "
                        + "-32022, not -32020")]
    public async Task A_newer_header_version_precedes_a_missing_header()
    {
        var rig = new EraRig { OmitMcpHeaders = true };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [Header(VersionHeader, Newer)]);

        Assert.Equal(Unsupported(Newer), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a newer version in _meta and a mismatching header answer "
                        + "-32022 with the id of the request")]
    public async Task A_newer_meta_version_precedes_a_mismatch()
    {
        var rig = new EraRig { OmitMcpHeaders = true };

        var answer = await rig.RunAsync(
            McpEras.Both, MetaBody("tools/call", Newer, "echo"), [ModernHeader, Header(MethodHeader, "tools/list")]);

        Assert.Equal(Unsupported(Newer, "7"), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a newer version in the header and a mismatching _meta answer "
                        + "-32022")]
    public async Task A_newer_header_version_precedes_a_meta_mismatch()
    {
        var answer = await new EraRig().RunAsync(
            McpEras.Both, MetaBody("tools/list", "2025-06-18"), [Header(VersionHeader, Newer)]);

        Assert.Equal(Unsupported(Newer), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a missing Mcp-Method and a mismatching Mcp-Name answer 400 "
                        + "naming Mcp-Method")]
    public async Task A_missing_header_precedes_a_mismatch()
    {
        var rig = new EraRig { OmitMcpHeaders = true };

        var answer = await rig.RunAsync(McpEras.Both, ToolsCall, [ModernHeader, Header(NameHeader, "other")]);

        Assert.Equal(Missing(MethodHeader), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: an unauthenticated caller with a missing Mcp-Method gets 400")]
    public async Task A_missing_header_precedes_authentication()
    {
        var rig = new EraRig { OmitMcpHeaders = true, Authenticate = _ => null };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [ModernHeader]);

        Assert.Equal(Missing(MethodHeader), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: an unauthenticated caller with a mismatching body gets 401, "
                        + "not -32020")]
    public async Task A_mismatch_never_precedes_authentication()
    {
        var rig = new EraRig { OmitMcpHeaders = true, Authenticate = _ => null };

        var answer = await rig.RunAsync(McpEras.Both, ToolsCall, [ModernHeader, Header(MethodHeader, "tools/list")]);

        Assert.Equal(401, answer.Status);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: an unauthenticated caller with a mismatching body never has "
                        + "its body read")]
    public async Task An_unauthenticated_modern_request_causes_no_body_read()
    {
        var rig = new EraRig { OmitMcpHeaders = true, Authenticate = _ => null };
        var body = new CountingStream();

        var answer = await rig.RunAsync(
            McpEras.Both, ToolsCall, [ModernHeader, Header(MethodHeader, "tools/list")], requestBody: body);

        Assert.Equal(401, answer.Status);
        Assert.Equal(0, body.Reads);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a missing Mcp-Method and a body that is not JSON answer 400, "
                        + "not 415")]
    public async Task A_missing_header_precedes_the_media_type()
    {
        var rig = new EraRig { OmitMcpHeaders = true };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [ModernHeader], contentType: "text/plain");

        Assert.Equal(Missing(MethodHeader), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: 415 precedes a mismatch, which needs the body")]
    public async Task The_media_type_precedes_a_mismatch()
    {
        var rig = new EraRig { OmitMcpHeaders = true };

        var answer = await rig.RunAsync(
            McpEras.Both, ToolsCall, [ModernHeader, Header(MethodHeader, "tools/list")], contentType: "text/plain");

        Assert.Equal(415, answer.Status);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a mismatch and an unknown method answer -32020, not 404")]
    public async Task A_mismatch_precedes_the_routing()
    {
        var rig = new EraRig { OmitMcpHeaders = true };

        var answer = await rig.RunAsync(
            McpEras.Both, """{"jsonrpc":"2.0","id":7,"method":"nope"}""", [ModernHeader, Header(MethodHeader, "tools/list")]);

        Assert.Equal(Mismatch(MethodHeader), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: a mismatch and a body that does not parse answer by the "
                        + "framing: the body is not judged")]
    public async Task A_body_that_does_not_parse_is_framed()
    {
        var rig = new EraRig { OmitMcpHeaders = true };

        var answer = await rig.RunAsync(McpEras.Both, "{", [ModernHeader, Header(MethodHeader, "tools/list")]);

        Assert.Contains("\"code\":-32700", answer.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] precedence: the version mismatch, the method mismatch and the name "
                        + "mismatch are judged in that order")]
    public async Task The_mismatches_are_judged_in_a_fixed_order()
    {
        var rig = new EraRig { OmitMcpHeaders = true };
        var headers = new[] { ModernHeader, Header(MethodHeader, "tools/list"), Header(NameHeader, "other") };

        var all = await rig.RunAsync(McpEras.Both, MetaBody("tools/call", "2025-06-18", "echo"), headers);
        var two = await rig.RunAsync(McpEras.Both, MetaBody("tools/call", Modern, "echo"), headers);
        var name = await rig.RunAsync(
            McpEras.Both, MetaBody("tools/call", Modern, "echo"),
            [ModernHeader, Header(MethodHeader, "tools/call"), Header(NameHeader, "other")]);

        Assert.Equal(Mismatch(VersionHeader), Describe(all));
        Assert.Equal(Mismatch(MethodHeader), Describe(two));
        Assert.Equal(Mismatch(NameHeader), Describe(name));
    }
}
