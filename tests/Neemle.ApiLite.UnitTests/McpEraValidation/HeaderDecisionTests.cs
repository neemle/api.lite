using Xunit;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

// The decisions of the plan (D-R1 .. D-R5): what the modern path does with a version header that is repeated,
// comma-separated or padded, and where a refusal gets its id.
[Trait("Layer", "Unit")]
public sealed class HeaderDecisionTests
{
    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] D-R1: 2026-07-28 followed by a comma is the modern marker and is refused "
                          + "-32020 naming MCP-Protocol-Version before authentication, id null")]
    [InlineData("2026-07-28,")]
    [InlineData("2026-07-28 ,")]
    [InlineData(",2026-07-28")]
    public async Task A_version_header_with_a_comma_is_refused(string value)
    {
        var rig = new EraRig { Authenticate = _ => null };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [Header(VersionHeader, value)]);

        Assert.Equal(Missing(VersionHeader), Describe(answer));
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] D-R1: a repeated or comma-listed version header is no marker: it is "
                          + "served by the legacy path as before, and refused -32020 when the _meta marks the request modern")]
    [InlineData("2026-07-28", "2026-07-28")]
    [InlineData("2026-07-28, 2025-06-18", null)]
    [InlineData("2025-06-18", "2026-07-28")]
    public async Task A_repeated_version_header_is_no_marker(string first, string? second)
    {
        var values = second is null ? new[] { first } : [first, second];
        var rig = new EraRig();

        var plain = await rig.RunAsync(McpEras.Both, ToolsList, [Header(VersionHeader, values)]);
        var marked = await rig.RunAsync(McpEras.Both, MetaBody("tools/list", Modern), [Header(VersionHeader, values)]);

        Assert.Equal(["legacy:caller-1"], plain.Served);
        Assert.Equal(Missing(VersionHeader, "7"), Describe(marked));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] D-R2: nothing is trimmed: a padded Mcp-Method or Mcp-Name never equals "
                        + "the body value")]
    public async Task A_padded_value_is_a_mismatch()
    {
        var rig = new EraRig { OmitMcpHeaders = true };

        var method = await rig.RunAsync(
            McpEras.Both, ToolsList, [ModernHeader, Header(MethodHeader, " tools/list")]);
        var name = await rig.RunAsync(
            McpEras.Both, ToolsCall, [ModernHeader, Header(MethodHeader, "tools/call"), Header(NameHeader, "echo\t")]);

        Assert.Equal(Mismatch(MethodHeader), Describe(method));
        Assert.Equal(Mismatch(NameHeader), Describe(name));
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] D-R2 (QA F2): a version header with whitespace after the date is no "
                          + "marker: served by the legacy path as before, and refused -32020 when the _meta marks the "
                          + "request modern")]
    [InlineData(" 2026-07-28 ")]
    [InlineData("2026-07-28 ")]
    [InlineData("2026-07-28\t")]
    public async Task A_version_header_padded_after_the_date_is_no_marker(string value)
    {
        var rig = new EraRig();

        var plain = await rig.RunAsync(McpEras.Both, ToolsList, [Header(VersionHeader, value)]);
        var marked = await rig.RunAsync(McpEras.Both, MetaBody("tools/list", Modern), [Header(VersionHeader, value)]);

        Assert.Equal(["legacy:caller-1"], plain.Served);
        Assert.Equal(Missing(VersionHeader, "7"), Describe(marked));
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] D-R2 (QA F2): the decision of APIL-82 reads a version header with "
                          + "whitespace before the date as the modern marker (it trims the front); the raw value is not the "
                          + "version, so the request is refused -32020 before authentication, id null")]
    [InlineData("\t2026-07-28")]
    [InlineData("  2026-07-28")]
    public async Task A_version_header_padded_before_the_date_is_refused(string value)
    {
        var rig = new EraRig { Authenticate = _ => null };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [Header(VersionHeader, value)]);

        Assert.Equal(Missing(VersionHeader), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] D-R3: a refusal before authentication carries id null, one after it "
                        + "carries the id of the request, a string id as written")]
    public async Task A_refusal_carries_its_id_by_when_it_is_made()
    {
        var rig = new EraRig { OmitMcpHeaders = true };
        const string body = """{"jsonrpc":"2.0","id":"req-9","method":"tools/list"}""";

        var before = await rig.RunAsync(McpEras.Both, body, [ModernHeader]);
        var after = await rig.RunAsync(McpEras.Both, body, [ModernHeader, Header(MethodHeader, "ping")]);
        var withoutId = await rig.RunAsync(
            McpEras.Both, """{"jsonrpc":"2.0","id":{"x":1},"method":"tools/list"}""", [ModernHeader, Header(MethodHeader, "ping")]);

        Assert.Equal(Missing(MethodHeader), Describe(before));
        Assert.Equal(Mismatch(MethodHeader, "\"req-9\""), Describe(after));
        Assert.Equal(Mismatch(MethodHeader, "null"), Describe(withoutId));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] D-R4: an unauthenticated modern request without Mcp-Method is refused 400, "
                        + "not 401: it reveals nothing and mirrors the version decision")]
    public async Task An_unauthenticated_request_without_a_method_header_is_refused_400()
    {
        var rig = new EraRig { OmitMcpHeaders = true, Authenticate = _ => null };

        var answer = await rig.RunAsync(McpEras.Both, ToolsList, [ModernHeader]);

        Assert.Equal(Missing(MethodHeader), Describe(answer));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] D-R5: the check runs before the framing, so a notification is refused "
                        + "where the framing would have swallowed its answer")]
    public async Task A_notification_is_refused_before_the_framing()
    {
        var rig = new EraRig { OmitMcpHeaders = true };

        var answer = await rig.RunAsync(
            McpEras.Both, """{"jsonrpc":"2.0","method":"tools/list"}""", [ModernHeader, Header(MethodHeader, "ping")]);

        Assert.Equal(Mismatch(MethodHeader, "null"), Describe(answer));
    }
}
