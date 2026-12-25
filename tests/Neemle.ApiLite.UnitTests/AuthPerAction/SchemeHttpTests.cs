using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Neemle.ApiLite.Tests.AuthFixtures;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class SchemeHttpTests
{
    private sealed record Providers(HeaderProvider Jwt, HeaderProvider Key);

    private static async Task With(
        Func<HttpClient, Providers, Providers, Task> act, string? keyPrincipalScheme = null)
    {
        McpSecurityFixtures.Reset();
        var rest = new Providers(
            new HeaderProvider("jwt", advertised: true),
            new HeaderProvider("key", keyPrincipalScheme, advertised: true));
        var mcp = new Providers(new HeaderProvider("jwt"), new HeaderProvider("key", keyPrincipalScheme));
        await using var app = await SchemeFixture.StartAsync(o =>
        {
            o.Auth.Rest.Use(rest.Jwt).Use(rest.Key);
            o.Auth.Mcp.Use(mcp.Jwt).Use(mcp.Key);
        });
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        await act(client, rest, mcp);
    }

    private static async Task<(HttpStatusCode Status, string Body, string Challenge)> Get(
        HttpClient client, string path, string? credential)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (credential is not null) request.Headers.Add(HeaderProvider.Header, credential);
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(),
            response.Headers.WwwAuthenticate.ToString());
    }

    private static async Task<string> Post(HttpClient client, string body, string? credential)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (credential is not null) request.Headers.Add(HeaderProvider.Header, credential);
        using var response = await client.SendAsync(request);
        return await response.Content.ReadAsStringAsync();
    }

    private static async Task<string[]> Listed(HttpClient client, string? credential)
    {
        var wire = await Post(client, """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""", credential);
        using var document = JsonDocument.Parse(wire);
        return [.. document.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
            .Select(t => t.GetProperty("name").GetString()!).Order(StringComparer.Ordinal)];
    }

    private static async Task<McpSecurityHarness.Answer> Call(
        HttpClient client, string tool, string? credential, string arguments = "{}") =>
        McpSecurityHarness.Read(await Post(client, McpCallBody.Of(tool, arguments), credential));

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC1] a restricted REST action serves the listed provider's caller "
        + "and answers 401 to another's with the listed provider's challenge, without asking a provider outside "
        + "the list")]
    public Task A_restricted_action_asks_only_its_providers() => With(async (client, rest, _) =>
    {
        var served = await Get(client, "/api/v1/sch/key", "key");
        var refused = await Get(client, "/api/v1/sch/key", "jwt");

        Assert.Equal((HttpStatusCode.OK, "ran"), (served.Status, served.Body));
        Assert.Equal(HttpStatusCode.Unauthorized, refused.Status);
        Assert.Equal("Bearer scope=\"key.read\"", refused.Challenge);
        Assert.Equal((0, 2), (rest.Jwt.Calls, rest.Key.Calls));
    });

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC1] an unrestricted action and a list of both still ask the "
        + "surface's providers in surface order")]
    public Task Other_actions_are_walked_as_before() => With(async (client, rest, _) =>
    {
        var any = await Get(client, "/api/v1/sch/any", "jwt");
        var pair = await Get(client, "/api/v1/sch/pair", "jwt");
        var open = await Get(client, "/api/v1/sch/open", null);
        var missing = await Get(client, "/api/v1/sch/any", null);

        Assert.Equal(HttpStatusCode.OK, any.Status);
        Assert.Equal(HttpStatusCode.OK, pair.Status);
        Assert.Equal(HttpStatusCode.OK, open.Status);
        Assert.Equal("Bearer scope=\"jwt.read\"", missing.Challenge);
        Assert.Equal((4, 2), (rest.Jwt.Calls, rest.Key.Calls));
    });

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC7] a provider whose principal names another scheme is refused "
        + "by the restriction on both surfaces")]
    public Task A_principal_naming_another_scheme_is_refused() => With(
        async (client, _, _) =>
        {
            var rest = await Get(client, "/api/v1/sch/key", "key");
            var listed = await Listed(client, "key");
            var call = await Call(client, "sch.key", "key");

            Assert.Equal(HttpStatusCode.Unauthorized, rest.Status);
            Assert.DoesNotContain("sch.key", listed);
            Assert.Equal((true, "Unauthorized"), (call.IsError, call.Text));
            Assert.Equal(0, McpSecurityFixtures.Ran);
        },
        keyPrincipalScheme: "other");

    [Fact(DisplayName = "[SEC][UC-029] [APIL-137 AC2] [AC3] tools/list hides a tool restricted to another provider, "
        + "and the walk runs once for the POST whatever the tools' lists")]
    public Task The_list_holds_the_tools_the_callers_provider_may_call() => With(async (client, _, mcp) =>
    {
        var jwt = await Listed(client, "jwt");

        Assert.Equal((1, 0), (mcp.Jwt.Calls, mcp.Key.Calls));
        Assert.Equal(["sch.any", "sch.jwt", "sch.pair"], jwt);
        Assert.Equal(["sch.any", "sch.key", "sch.pair"], await Listed(client, "key"));
        Assert.Empty(await Listed(client, null));
    });

    [Theory(DisplayName = "[SEC][UC-029] [APIL-137 AC2] a direct call of a tool restricted to another provider "
        + "answers what an anonymous call gets, before its arguments are judged, and runs nothing")]
    [InlineData("{}")]
    [InlineData("{\"surprise\":1}")]
    public Task A_direct_call_is_refused_as_anonymous(string arguments) => With(async (client, _, _) =>
    {
        var other = await Call(client, "sch.key", "jwt", arguments);
        var anonymous = await Call(client, "sch.key", null, arguments);

        Assert.Equal((true, "Unauthorized"), (other.IsError, other.Text));
        Assert.Equal((anonymous.IsError, anonymous.Text, anonymous.Kind), (other.IsError, other.Text, other.Kind));
        Assert.Equal(0, McpSecurityFixtures.Ran);
    });

    [Theory(DisplayName = "[SEC][UC-029] [APIL-137 AC2] an allowed caller calls the tool")]
    [InlineData("sch.key", "key")]
    [InlineData("sch.jwt", "jwt")]
    [InlineData("sch.pair", "key")]
    [InlineData("sch.pair", "jwt")]
    public Task An_allowed_caller_calls(string tool, string credential) => With(async (client, _, _) =>
    {
        var answer = await Call(client, tool, credential);

        Assert.False(answer.IsError, answer.Wire);
        Assert.Equal(1, McpSecurityFixtures.Ran);
    });
}
