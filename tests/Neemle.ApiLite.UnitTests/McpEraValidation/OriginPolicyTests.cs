using Xunit;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class OriginPolicyTests
{
    private const string Http = "http";
    private const string Https = "https";
    private const string Own = "example.test:5000";
    private const string App = "https://app.example.test";

    public static TheoryData<McpEras, string, string, string, string[]?, string[], bool> Rows { get; } = BuildRows();

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] the Origin table: every row is answered as it says on the Legacy, "
                          + "Modern and Both eras")]
    [MemberData(nameof(Rows))]
    public async Task An_origin_is_judged_by_the_decided_rule(
        McpEras eras, string name, string scheme, string host, string[]? origin, string[] allowed, bool passes)
    {
        var rig = new EraRig { Scheme = scheme, Host = host, AllowedOrigins = allowed };
        var headers = new List<(string Name, string[] Values)>();
        if (eras == McpEras.Modern) headers.Add(ModernHeader);
        if (origin is not null) headers.Add(("Origin", origin));

        var answer = await rig.RunAsync(eras, ToolsList, headers);

        if (passes)
        {
            Assert.True(answer.Status == 200 && answer.Served.Count == 1, $"{name}: expected served but was {Describe(answer)}");
            return;
        }

        Assert.True(Describe(answer) == Forbidden && answer.Served.Count == 0, $"{name}: expected 403 but was {Describe(answer)}");
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] a refused Origin never reaches authentication, the body or a handler: "
                        + "an unauthenticated caller with a bad Origin gets 403, not 401")]
    public async Task The_origin_is_judged_before_authentication_and_the_body()
    {
        var body = new CountingStream();
        var rig = new EraRig { Authenticate = _ => null, Scheme = Http, Host = Own };

        var answer = await rig.RunAsync(McpEras.Both, null, [("Origin", ["http://evil.test"])], requestBody: body);

        Assert.Equal(Forbidden, Describe(answer));
        Assert.Equal(0, body.Reads);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] a request with no Origin is served by a host whose services hold no "
                        + "options")]
    public async Task A_request_without_an_origin_needs_no_options()
    {
        var answer = await new EraRig().RunAsync(McpEras.Legacy, ToolsList);

        Assert.Equal(200, answer.Status);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] AllowedOrigins is empty by default and holds what the host adds")]
    public void The_allow_list_is_empty_by_default()
    {
        var options = new McpOptions();
        Assert.Empty(options.AllowedOrigins);

        options.AllowedOrigins.Add(App);

        Assert.Equal([App], options.AllowedOrigins);
    }

    private static TheoryData<McpEras, string, string, string, string[]?, string[], bool> BuildRows()
    {
        var rows = new TheoryData<McpEras, string, string, string, string[]?, string[], bool>();
        foreach (var eras in new[] { McpEras.Legacy, McpEras.Modern, McpEras.Both })
        {
            void Row(string name, string scheme, string host, string[]? origin, string[] allowed, bool passes) =>
                rows.Add(eras, name, scheme, host, origin, allowed, passes);
            void OwnRow(string name, string[]? origin, bool passes) => Row(name, Http, Own, origin, [], passes);
            void Listed(string name, string origin, string[] allowed, bool passes) =>
                Row(name, Http, Own, [origin], allowed, passes);

            OwnRow("absent passes", null, true);
            OwnRow("equal to the own origin passes", ["http://example.test:5000"], true);
            OwnRow("scheme and host in capitals pass", ["HTTP://EXAMPLE.TEST:5000"], true);
            OwnRow("a trailing slash is refused", ["http://example.test:5000/"], false);
            OwnRow("a path is refused", ["http://example.test:5000/path"], false);
            OwnRow("the default port against 5000 is refused", ["http://example.test"], false);
            OwnRow("another scheme is refused", ["https://example.test:5000"], false);
            OwnRow("another host is refused", ["http://other.test:5000"], false);
            OwnRow("a user is refused", ["http://user@example.test:5000"], false);
            OwnRow("null is refused unless configured", ["null"], false);
            OwnRow("an empty value is refused", [""], false);
            OwnRow("a comma list is refused", ["http://example.test:5000, http://evil.test"], false);
            OwnRow("two Origin lines are refused", ["http://example.test:5000", "http://example.test:5000"], false);
            OwnRow("a query is refused", ["http://example.test:5000?x=1"], false);
            OwnRow("a fragment is refused", ["http://example.test:5000#x"], false);
            OwnRow("a backslash is refused", ["http://example.test:5000\\"], false);
            OwnRow("a space is refused", ["http://example.test:5000 "], false);
            OwnRow("a host outside ASCII is refused", ["http://exämple.test:5000"], false);
            OwnRow("a scheme that is not http or https is refused", ["ftp://example.test:5000"], false);
            OwnRow("no scheme is refused", ["example.test:5000"], false);
            OwnRow("no host is refused", ["http://:5000"], false);
            OwnRow("port 0 is refused", ["http://example.test:0"], false);
            OwnRow("port 65536 is refused", ["http://example.test:65536"], false);
            OwnRow("a port that is not a number is refused", ["http://example.test:abc"], false);
            OwnRow("an empty port is refused", ["http://example.test:"], false);
            OwnRow("a signed port is refused", ["http://example.test:+5000"], false);
            OwnRow("8 KB of text is refused", [new string('a', 8192)], false);
            OwnRow("an 8 KB host is refused", ["http://" + new string('a', 8192) + ":5000"], false);
            Listed("an origin in AllowedOrigins passes", App, [App], true);
            Listed("the same origin not in the list is refused", App, [], false);
            Listed("another origin in the list does not help", App, ["https://other.example.test"], false);
            Listed("the list is compared as the origin is", "https://app.example.test:443", ["HTTPS://App.Example.Test"], true);
            Listed("an entry that is no origin never matches", App, ["not an origin", "", "https://"], false);
            Listed("null passes when the list holds null", "null", ["null"], true);
            Listed("null in capitals is no null", "NULL", ["null"], false);
            Listed("the own origin needs no entry when others are listed", "http://example.test:5000", [App], true);
            Row("https with no port: the default port passes", Https, "example.test", ["https://example.test:443"], [], true);
            Row("https with no port: no port passes", Https, "example.test", ["https://example.test"], [], true);
            Row("https with no port: 444 is refused", Https, "example.test", ["https://example.test:444"], [], false);
            Row("http with no port: 80 passes", Http, "example.test", ["http://example.test:80"], [], true);
            Row("a TLS-terminating proxy: the public origin is refused", Http, "public.test", ["https://public.test"], [], false);
            Row("a TLS-terminating proxy: the public origin passes when listed", Http, "public.test", ["https://public.test"], ["https://public.test"], true);
            Row("an IPv6 host passes", Http, "[::1]:5000", ["http://[::1]:5000"], [], true);
            Row("an IPv6 host without a port passes", Http, "[::1]", ["http://[::1]"], [], true);
            Row("an empty Host matches nothing", Http, "", ["http://example.test:5000"], [], false);
            Row("an empty Host matches no empty origin", Http, "", ["http://"], [], false);
            Row("a forged Host and an equal Origin pass: the stated limit", Http, "evil.test", ["http://evil.test"], [], true);
            Row("the attacker Origin with the real Host is refused", Http, Own, ["http://evil.test:5000"], [], false);
            Row("the attacker Origin with the real Host passes when listed", Http, Own, ["http://evil.test:5000"], ["http://evil.test:5000"], true);
        }

        return rows;
    }
}
