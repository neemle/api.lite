using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class EraClassificationTests
{
    private const string Modern = "2026-07-28";
    private const string Both = "[\"2026-07-28\",\"2025-06-18\"]";
    private const string LegacyOnly = "[\"2025-06-18\"]";
    private const string ModernOnly = "[\"2026-07-28\"]";

    public static TheoryData<string, McpEras, string[]?, string?, string, string> Rows { get; } = BuildRows();

    [Theory(DisplayName = "[SEC][UC-041] [APIL-82] the classification table names, per row, the era a request is served "
                          + "by or the refusal it gets")]
    [MemberData(nameof(Rows))]
    public async Task A_row_is_classified_as_its_name_says(
        string name, McpEras eras, string[]? header, string? meta, string method, string expected)
    {
        var rig = new EraRig();
        var answer = await rig.RunAsync(eras, Request(method, meta), header is null ? null : [("MCP-Protocol-Version", header)]);

        Assert.True(Describe(answer, method) == expected, $"{name}: expected {expected} but was {Describe(answer, method)}");
    }

    private static string Describe(EraAnswer answer, string method) =>
        answer.Served switch
        {
            [{ } only] when only == "legacy:caller-1" => "legacy",
            [{ } only] when only == "modern:" + method + ":7:caller-1" => "modern",
            _ => answer.Status + " " + answer.Body,
        };

    // APIL-86: a tools/call names its tool, so that the rig can send the Mcp-Name a modern request carries.
    private static string Request(string method, string? meta)
    {
        var parameters = new List<string>();
        if (method == "tools/call") parameters.Add("\"name\":\"echo\"");
        if (meta is not null) parameters.Add("\"_meta\":{\"io.modelcontextprotocol/protocolVersion\":" + meta + "}");
        return "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"" + method + "\""
            + (parameters.Count == 0 ? "" : ",\"params\":{" + string.Join(",", parameters) + "}")
            + "}";
    }

    private static string Refusal(string supported, string? requested, string id = "7") =>
        "400 {\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"error\":{\"code\":-32022,\"message\":\"Unsupported protocol version\","
        + "\"data\":{\"supported\":" + supported + (requested is null ? "" : ",\"requested\":\"" + requested + "\"") + "}}}";

    private static string NotFound(string method) =>
        "404 {\"jsonrpc\":\"2.0\",\"id\":7,\"error\":{\"code\":-32601,\"message\":\"Method not found: " + method + "\"}}";

    private static TheoryData<string, McpEras, string[]?, string?, string, string> BuildRows()
    {
        const string list = "tools/list";
        var rows = new TheoryData<string, McpEras, string[]?, string?, string, string>();
        void Add(string name, McpEras eras, string[]? header, string? meta, string method, string expected) =>
            rows.Add(name, eras, header, meta, method, expected);

        Add("Both: no marker is legacy", McpEras.Both, null, null, list, "legacy");
        Add("Both: 2025-06-18 is legacy", McpEras.Both, ["2025-06-18"], null, list, "legacy");
        Add("Both: 2025-03-26 is legacy", McpEras.Both, ["2025-03-26"], null, list, "legacy");
        Add("Both: 2025-11-25 is legacy", McpEras.Both, ["2025-11-25"], null, list, "legacy");
        Add("Both: 2026-07-27 (the day before) is legacy", McpEras.Both, ["2026-07-27"], null, list, "legacy");
        Add("Both: 2026-07-28 is modern", McpEras.Both, [Modern], null, list, "modern");
        Add("Both: 2026-07-29 is newer", McpEras.Both, ["2026-07-29"], null, list, Refusal(Both, "2026-07-29", "null"));
        Add("Both: 2099-01-01 is newer", McpEras.Both, ["2099-01-01"], null, list, Refusal(Both, "2099-01-01", "null"));
        Add("Both: garbage is legacy", McpEras.Both, ["garbage"], null, list, "legacy");
        Add("Both: a date with an impossible day is legacy", McpEras.Both, ["2026-02-30"], null, list, "legacy");
        Add("Both: a date of ten full-width digits is legacy", McpEras.Both, ["２０２６-07-28"], null, list, "legacy");
        Add("Both: a ten character non-date is legacy", McpEras.Both, ["2026/07/28"], null, list, "legacy");
        Add("Both: empty is legacy", McpEras.Both, [""], null, list, "legacy");
        Add("Both: 8 KB is legacy", McpEras.Both, [new string('a', 8192)], null, list, "legacy");
        Add("Both: non-ASCII is legacy", McpEras.Both, ["日本語日本語日本語日本語"], null, list, "legacy");
        Add("Both: repeated modern value is legacy", McpEras.Both, [Modern, Modern], null, list, "legacy");
        Add("Both: repeated newer value is legacy", McpEras.Both, ["2099-01-01", "2099-01-01"], null, list, "legacy");
        Add("Both: meta equal is modern, and refused for the missing version header (APIL-86)", McpEras.Both, null, "\"2026-07-28\"", list, ValidationFacts.Missing("MCP-Protocol-Version", "7"));
        Add("Both: meta older is legacy", McpEras.Both, null, "\"2025-06-18\"", list, "legacy");
        Add("Both: meta garbage is legacy", McpEras.Both, null, "\"garbage\"", list, "legacy");
        Add("Both: meta not a string is legacy", McpEras.Both, null, "20260728", list, "legacy");
        Add("Both: meta newer is refused", McpEras.Both, null, "\"2099-01-01\"", list, Refusal(Both, "2099-01-01"));
        Add("Both: older header with equal meta is modern, and refused for the version header (APIL-86)", McpEras.Both, ["2025-11-25"], "\"2026-07-28\"", list, ValidationFacts.Missing("MCP-Protocol-Version", "7"));
        Add("Both: modern header with older meta is modern, and refused for the mismatch (APIL-86)", McpEras.Both, [Modern], "\"2025-06-18\"", list, ValidationFacts.Mismatch("MCP-Protocol-Version"));
        Add("Both: modern header with equal meta is modern", McpEras.Both, [Modern], "\"2026-07-28\"", list, "modern");
        Add("Both: modern header with newer meta is refused", McpEras.Both, [Modern], "\"2099-01-01\"", list, Refusal(Both, "2099-01-01"));
        Add("Both: newer header with older meta is refused for the header", McpEras.Both, ["2099-01-01"], "\"2025-06-18\"", list, Refusal(Both, "2099-01-01", "null"));
        Add("Both: newer header with equal meta is refused for the header", McpEras.Both, ["2099-01-01"], "\"2026-07-28\"", list, Refusal(Both, "2099-01-01", "null"));
        Add("Both: newer header with newer meta is refused for the header", McpEras.Both, ["2099-01-01"], "\"2098-01-01\"", list, Refusal(Both, "2099-01-01", "null"));
        Add("Both: modern initialize is not found", McpEras.Both, [Modern], null, "initialize", NotFound("initialize"));
        Add("Both: modern ping is not found", McpEras.Both, [Modern], null, "ping", NotFound("ping"));
        Add("Both: modern resources/list is not found", McpEras.Both, [Modern], null, "resources/list", NotFound("resources/list"));
        Add("Both: modern tools/call reaches its handler", McpEras.Both, [Modern], null, "tools/call", "modern");
        Add("Both: modern server/discover reaches its handler", McpEras.Both, [Modern], null, "server/discover", "modern");
        Add("Both: a meta-marked ping is modern, and refused for the missing version header (APIL-86)", McpEras.Both, null, "\"2026-07-28\"", "ping", ValidationFacts.Missing("MCP-Protocol-Version", "7"));
        Add("Both: legacy initialize is legacy", McpEras.Both, null, null, "initialize", "legacy");
        Add("Both: legacy ping is legacy", McpEras.Both, ["2025-06-18"], null, "ping", "legacy");
        Add("Legacy: no marker is legacy", McpEras.Legacy, null, null, list, "legacy");
        Add("Legacy: 2025-03-26 is legacy", McpEras.Legacy, ["2025-03-26"], null, "initialize", "legacy");
        Add("Legacy: modern header is refused", McpEras.Legacy, [Modern], null, list, Refusal(LegacyOnly, Modern, "null"));
        Add("Legacy: modern meta is refused", McpEras.Legacy, null, "\"2026-07-28\"", list, Refusal(LegacyOnly, Modern));
        Add("Legacy: newer header is refused", McpEras.Legacy, ["2099-01-01"], null, list, Refusal(LegacyOnly, "2099-01-01", "null"));
        Add("Legacy: modern header with modern meta is refused for the header", McpEras.Legacy, [Modern], "\"2026-07-28\"", list, Refusal(LegacyOnly, Modern, "null"));
        Add("Modern: no marker initialize is refused", McpEras.Modern, null, null, "initialize", Refusal(ModernOnly, null));
        Add("Modern: 2025-03-26 initialize is refused", McpEras.Modern, ["2025-03-26"], null, "initialize", Refusal(ModernOnly, "2025-03-26"));
        Add("Modern: 2025-11-25 is refused", McpEras.Modern, ["2025-11-25"], null, list, Refusal(ModernOnly, "2025-11-25"));
        Add("Modern: repeated older values are refused", McpEras.Modern, ["2025-03-26", "2025-06-18"], null, list, Refusal(ModernOnly, "2025-03-26,2025-06-18"));
        Add("Modern: older meta is refused", McpEras.Modern, null, "\"2025-06-18\"", list, Refusal(ModernOnly, "2025-06-18"));
        Add("Modern: an empty header is refused with no value echoed", McpEras.Modern, [""], null, list, Refusal(ModernOnly, null));
        Add("Modern: modern header is modern", McpEras.Modern, [Modern], null, list, "modern");
        Add("Modern: modern meta is modern, and refused for the missing version header (APIL-86)", McpEras.Modern, null, "\"2026-07-28\"", list, ValidationFacts.Missing("MCP-Protocol-Version", "7"));
        Add("Modern: newer header is refused", McpEras.Modern, ["2099-01-01"], null, list, Refusal(ModernOnly, "2099-01-01", "null"));
        Add("Modern: garbage is refused", McpEras.Modern, ["garbage"], null, list, Refusal(ModernOnly, "garbage"));
        return rows;
    }
}
