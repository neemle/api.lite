using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.ValidationFacts;

namespace Neemle.ApiLite.Tests;

// The rows of AC1, AC2, AC3, AC4, AC6 and AC7 through a started Kestrel host on loopback (APIL-172): the real request
// line, headers and body, and the real response. The https and TLS-proxy rows of AC3 run in memory (OriginPolicyTests).
[Trait("Layer", "Unit")]
public sealed class ValidationHttpTests
{
    private const string OwnHost = "example.test:5000";
    private const string Own = "http://example.test:5000";

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] over HTTP: a modern POST missing each required header in turn is refused 400 "
                        + "naming it; one with every header, and no Accept, is served")]
    public async Task Each_required_header_is_required_over_http()
    {
        var rig = new EraRig();
        await using var host = await StartAsync(McpEras.Both, rig);
        using var client = ClientOf(host);

        var noMethod = await PostAsync(client, ToolsList, (VersionHeader, Modern));
        var noName = await PostAsync(client, ToolsCall, (VersionHeader, Modern), (MethodHeader, "tools/call"));
        var noVersion = await PostAsync(client, MetaBody("tools/list", Modern), (MethodHeader, "tools/list"));
        var complete = await PostAsync(client, ToolsCall, (VersionHeader, Modern), (MethodHeader, "tools/call"), (NameHeader, "echo"));
        var json = await PostAsync(client, ToolsList, (VersionHeader, Modern), (MethodHeader, "tools/list"), ("Accept", "application/json"));

        Assert.Equal(Missing(MethodHeader), Over(noMethod));
        Assert.Equal(Missing(NameHeader), Over(noName));
        Assert.Equal(Missing(VersionHeader, "7"), Over(noVersion));
        Assert.Equal(200, complete.Status);
        Assert.Equal(200, json.Status);
        Assert.Equal(["modern:tools/call:7:", "modern:tools/list:7:"], rig.ServedLog);
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] over HTTP: a header that disagrees with the body is refused 400 -32020; a "
                        + "case-only difference is a mismatch")]
    public async Task A_mismatch_is_refused_over_http()
    {
        await using var host = await StartAsync(McpEras.Both, new EraRig());
        using var client = ClientOf(host);

        var method = await PostAsync(client, ToolsCall, (VersionHeader, Modern), (MethodHeader, "tools/list"), (NameHeader, "echo"));
        var name = await PostAsync(client, ToolsCall, (VersionHeader, Modern), (MethodHeader, "tools/call"), (NameHeader, "a"));
        var caseOnly = await PostAsync(client, ToolsCall, (VersionHeader, Modern), (MethodHeader, "tools/call"), (NameHeader, "Echo"));
        var version = await PostAsync(
            client, MetaBody("tools/list", "2025-06-18"), (VersionHeader, Modern), (MethodHeader, "tools/list"));

        Assert.Equal(Mismatch(MethodHeader), Over(method));
        Assert.Equal(Mismatch(NameHeader), Over(name));
        Assert.Equal(Mismatch(NameHeader), Over(caseOnly));
        Assert.Equal(Mismatch(VersionHeader), Over(version));
    }

    [Theory(DisplayName = "[SEC][UC-041] [APIL-86] over HTTP, on every era: the Origin of a request is judged against its own "
                          + "origin, the Host the client sent")]
    [InlineData(McpEras.Legacy)]
    [InlineData(McpEras.Modern)]
    [InlineData(McpEras.Both)]
    public async Task The_origin_is_judged_over_http(McpEras eras)
    {
        await using var host = await StartAsync(eras, new EraRig());
        using var client = ClientOf(host);
        var marker = eras == McpEras.Modern ? new[] { (VersionHeader, Modern), (MethodHeader, "tools/list") } : [];

        async Task<string> Ask(string? origin, string hostHeader = OwnHost) =>
            Over(await PostAsync(
                client, ToolsList,
                [.. marker, ("Host", hostHeader), .. origin is null ? Array.Empty<(string, string)>() : [("Origin", origin)]]));

        Assert.StartsWith("200 ", await Ask(null), StringComparison.Ordinal);
        Assert.StartsWith("200 ", await Ask(Own), StringComparison.Ordinal);
        Assert.StartsWith("200 ", await Ask("HTTP://EXAMPLE.TEST:5000"), StringComparison.Ordinal);
        Assert.Equal(Forbidden, await Ask(Own + "/"));
        Assert.Equal(Forbidden, await Ask(Own + "/path"));
        Assert.Equal(Forbidden, await Ask("http://example.test"));
        Assert.Equal(Forbidden, await Ask("https://example.test:5000"));
        Assert.Equal(Forbidden, await Ask("http://other.test:5000"));
        Assert.Equal(Forbidden, await Ask("http://user@example.test:5000"));
        Assert.Equal(Forbidden, await Ask("null"));
        Assert.Equal(Forbidden, await Ask(""));
        Assert.Equal(Forbidden, await Ask("http://example.test:5000, http://evil.test"));
        Assert.Equal(Forbidden, await Ask(Own, "other.test:5000"));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] AC4 over HTTP: with the default rule a request whose Host and Origin are the "
                        + "same attacker-controlled value passes (the stated limit); AllowedOrigins is the control that "
                        + "decides a cross-origin call")]
    public async Task The_stated_limit_and_the_allow_list_over_http()
    {
        await using var open = await StartAsync(McpEras.Both, new EraRig());
        await using var listed = await StartAsync(McpEras.Both, new EraRig(), o => o.Mcp.AllowedOrigins.Add("http://evil.test:5000"));
        using var openClient = ClientOf(open);
        using var listedClient = ClientOf(listed);

        var forged = await PostAsync(openClient, ToolsList, ("Host", "evil.test"), ("Origin", "http://evil.test"));
        var crossOrigin = await PostAsync(openClient, ToolsList, ("Host", OwnHost), ("Origin", "http://evil.test:5000"));
        var allowed = await PostAsync(listedClient, ToolsList, ("Host", OwnHost), ("Origin", "http://evil.test:5000"));
        var stillRefused = await PostAsync(listedClient, ToolsList, ("Host", OwnHost), ("Origin", "http://other.test:5000"));

        Assert.Equal(200, forged.Status);
        Assert.Equal(Forbidden, Over(crossOrigin));
        Assert.Equal(200, allowed.Status);
        Assert.Equal(Forbidden, Over(stillRefused));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] over HTTP: header values of 8 KB are refused without an echo of more than 64 "
                        + "characters and without an unhandled exception")]
    public async Task A_large_header_is_refused_over_http()
    {
        var large = new string('a', 8192);
        await using var host = await StartAsync(McpEras.Both, new EraRig());
        using var client = ClientOf(host);

        var origin = await PostAsync(client, ToolsList, ("Origin", large));
        var method = await PostAsync(client, ToolsList, (VersionHeader, Modern), (MethodHeader, large));
        var name = await PostAsync(client, ToolsCall, (VersionHeader, Modern), (MethodHeader, "tools/call"), (NameHeader, large));
        var version = await PostAsync(client, MetaBody("tools/list", Modern), (VersionHeader, large), (MethodHeader, "tools/list"));

        Assert.Equal(Forbidden, Over(origin));
        Assert.Equal(Mismatch(MethodHeader), Over(method));
        Assert.Equal(Mismatch(NameHeader), Over(name));
        Assert.Equal(Missing(VersionHeader, "7"), Over(version));
        Assert.All(
            new[] { origin, method, name, version }, reply => Assert.True(LongestRun(reply.Body, 'a') <= 64, reply.Body));
    }

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] over HTTP: the order of record: a bad Origin before a newer version, a newer "
                        + "version before a missing header, a missing header before a mismatch")]
    public async Task The_order_of_record_holds_over_http()
    {
        await using var host = await StartAsync(McpEras.Both, new EraRig());
        using var client = ClientOf(host);

        var origin = await PostAsync(
            client, ToolsList, ("Host", OwnHost), ("Origin", "http://evil.test:5000"), (VersionHeader, "2099-01-01"));
        var newer = await PostAsync(client, ToolsList, (VersionHeader, "2099-01-01"));
        var missing = await PostAsync(client, ToolsCall, (VersionHeader, Modern), (NameHeader, "other"));
        var mismatch = await PostAsync(client, ToolsCall, (VersionHeader, Modern), (MethodHeader, "tools/list"), (NameHeader, "other"));

        Assert.Equal(Forbidden, Over(origin));
        Assert.Equal(Unsupported("2099-01-01"), Over(newer));
        Assert.Equal(Missing(MethodHeader), Over(missing));
        Assert.Equal(Mismatch(MethodHeader), Over(mismatch));
    }

    private static string Over(WireReply reply) => reply.Status + " " + reply.Body;

    private static Task<LoopbackMcpHost> StartAsync(McpEras eras, EraRig rig, Action<ApiLiteOptions>? configure = null) =>
        ValidationFacts.StartAsync(eras, rig, configure);

    private static HttpClient ClientOf(LoopbackMcpHost host) => ValidationFacts.ClientOf(host);

    private static Task<WireReply> PostAsync(HttpClient client, string body, params (string Name, string Value)[] headers) =>
        ValidationFacts.PostAsync(client, body, headers);
}

// The same legacy pin host through MapApiLite: the production wiring carries McpOptions.AllowedOrigins to the router.
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class OriginMapApiLiteTests
{
    private const string App = "https://app.example.test";

    [Fact(DisplayName = "[SEC][UC-041] [APIL-86] through MapApiLite: an Origin in AllowedOrigins is served, an Origin that is not "
                        + "in it is refused 403, on the legacy era")]
    public async Task The_production_wiring_reads_the_allow_list()
    {
        await using var host = await LoopbackMcpHost.StartAsync(
            services => services.AddApiLite(options =>
            {
                LegacyPinHost.Configure(options);
                options.Mcp.AllowedOrigins.Add(App);
            }),
            routes => LegacyPinRegistry.MapIsolated(routes));
        using var client = ValidationFacts.ClientOf(host);

        var listed = await ValidationFacts.PostAsync(client, ToolsList, ("Origin", App));
        var unlisted = await ValidationFacts.PostAsync(client, ToolsList, ("Origin", "https://evil.example.test"));
        var none = await ValidationFacts.PostAsync(client, ToolsList);

        Assert.Equal(200, listed.Status);
        Assert.Equal(Forbidden, unlisted.Status + " " + unlisted.Body);
        Assert.Equal(200, none.Status);
    }
}
