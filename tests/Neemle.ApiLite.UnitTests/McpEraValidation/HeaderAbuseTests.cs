using Xunit;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

// AC6 (802): header values of 8 KB, repeated headers and non-ASCII text answer with a refusal that names the header or
// the rule, never an unhandled exception and never more than 64 characters of the value.
[Trait("Layer", "Unit")]
public sealed class HeaderAbuseTests
{
    private const string Refused = "400 {\"jsonrpc\":\"2.0\",\"id\":7,\"error\":{\"code\":-32020";
    private const string RefusedBefore = "400 {\"jsonrpc\":\"2.0\",\"id\":null,\"error\":{\"code\":-32020";
    private static readonly string Large = new('a', 8192);

    private static readonly Dictionary<string, (string Expected, string Body, (string Name, string[] Values)[] Headers)> Requests =
        new()
        {
            ["8 KB Origin"] = (Forbidden, ToolsList, [ModernHeader, ("Origin", [Large])]),
            ["8 KB Origin on two lines"] = (Forbidden, ToolsList, [ModernHeader, ("Origin", [Large, Large])]),
            ["non-ASCII Origin"] = (Forbidden, ToolsList, [ModernHeader, ("Origin", ["http://日本語.test:5000"])]),
            ["8 KB Mcp-Method"] = (Refused, ToolsList, [ModernHeader, (MethodHeader, [Large])]),
            ["8 KB Mcp-Name"] = (Refused, ToolsCall, [ModernHeader, (MethodHeader, ["tools/call"]), (NameHeader, [Large])]),
            ["non-ASCII Mcp-Method"] = (Refused, ToolsList, [ModernHeader, (MethodHeader, ["日本語"])]),
            ["non-ASCII Mcp-Name"] = (Refused, ToolsCall, [ModernHeader, (MethodHeader, ["tools/call"]), (NameHeader, ["日本語"])]),
            ["Mcp-Method on two lines"] = (RefusedBefore, ToolsList, [ModernHeader, (MethodHeader, ["tools/list", "tools/list"])]),
            ["Mcp-Name on two lines"] = (RefusedBefore, ToolsCall, [ModernHeader, (MethodHeader, ["tools/call"]), (NameHeader, ["echo", "echo"])]),
            ["8 KB MCP-Protocol-Version beside a modern _meta"] = (Missing(VersionHeader, "7"), MetaBody("tools/list", Modern), [(VersionHeader, [Large])]),
        };

    public static TheoryData<string> Names { get; } = new(Requests.Keys);

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] header values of 8 KB, repeated lines and non-ASCII text are refused "
                          + "without an unhandled exception and without echoing more than 64 characters")]
    [MemberData(nameof(Names))]
    public async Task A_hostile_header_is_refused_without_an_echo(string name)
    {
        var (expected, body, headers) = Requests[name];
        var rig = new EraRig { OmitMcpHeaders = true, Scheme = "http", Host = "example.test:5000" };

        var answer = await rig.RunAsync(McpEras.Both, body, headers);

        var described = Describe(answer);
        Assert.True(described.StartsWith(expected, StringComparison.Ordinal), $"{name}: {described[..Math.Min(200, described.Length)]}");
        Assert.True(answer.Body.Length < 400, name);
        Assert.True(LongestRun(answer.Body, 'a') <= 64, name);
    }
}
