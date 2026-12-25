using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class McpResourceMetadataRouteGroupTests
{
    private const string Root = "/.well-known/oauth-protected-resource";
    private const string Initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}""";

    [Theory(DisplayName = "[SEC][UC-032] [APIL-139 AC8] under a route group the document is at the origin root, not "
        + "under the group, and MCP stays under the group")]
    [InlineData("/g")]
    [InlineData("/a/b")]
    public async Task A_group_serves_at_the_origin_root(string prefix)
    {
        await using var host = await MetadataHost.StartMapped(
            o => Configure(o, "https://api.example" + prefix),
            app => app.MapGroup(prefix).MapApiLite());
        using var client = MetadataHost.Client(host);
        using var content = new StringContent(Initialize, Encoding.UTF8, "application/json");

        using var served = await client.GetAsync(Root + prefix + "/mcp");
        using var grouped = await client.GetAsync(prefix + Root + prefix + "/mcp");
        using var posted = await client.PostAsync(Root + prefix + "/mcp", null);
        using var mcp = await client.PostAsync(prefix + "/mcp", content);

        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        Assert.StartsWith(
            "{\"resource\":\"https://api.example" + prefix + "/mcp\"", await served.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, grouped.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, posted.StatusCode);
        Assert.Equal(HttpStatusCode.OK, mcp.StatusCode);
    }

    [Theory(DisplayName = "[UC-032] [APIL-139 AC8] nested groups and an empty group serve at the origin root too")]
    [InlineData("", "", "")]
    [InlineData("/a", "/b", "/a/b")]
    public async Task Nested_and_empty_groups(string outer, string inner, string prefix)
    {
        await using var host = await MetadataHost.StartMapped(
            o => Configure(o, "https://api.example" + prefix),
            app => app.MapGroup(outer).MapGroup(inner).MapApiLite());
        using var client = MetadataHost.Client(host);

        using var served = await client.GetAsync(Root + prefix + "/mcp");

        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC16e] MapApiLite under two route groups maps the document twice on one "
        + "path, and GET on it fails with 500")]
    public async Task Two_groups_collide_at_the_root()
    {
        await using var host = await MetadataHost.StartMapped(
            o => Configure(o, "https://api.example"),
            app =>
            {
                app.MapGroup("/one").MapApiLite();
                app.MapGroup("/two").MapApiLite();
            });
        using var client = MetadataHost.Client(host);
        using var content = new StringContent(Initialize, Encoding.UTF8, "application/json");

        using var document = await client.GetAsync(Root + "/mcp");
        using var mcp = await client.PostAsync("/two/mcp", content);

        Assert.Equal(HttpStatusCode.InternalServerError, document.StatusCode);
        Assert.Equal(HttpStatusCode.OK, mcp.StatusCode);
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC16e] two route groups that answer different hosts do not collide")]
    public async Task Groups_of_two_hosts_do_not_collide()
    {
        await using var host = await MetadataHost.StartMapped(
            o => Configure(o, "https://api.example"),
            app =>
            {
                app.MapGroup("").RequireHost("one.example").MapApiLite();
                app.MapGroup("").RequireHost("two.example").MapApiLite();
            });
        using var client = MetadataHost.Client(host);

        var statuses = new List<HttpStatusCode>();
        foreach (var name in new[] { "one.example", "two.example" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Root + "/mcp");
            request.Headers.Host = name;
            using var response = await client.SendAsync(request);
            statuses.Add(response.StatusCode);
        }

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK], statuses);
    }

    private static void Configure(ApiLiteOptions options, string publicBaseUrl)
    {
        options.PublicBaseUrl = publicBaseUrl;
        options.Auth.Mcp.Use(MetadataHost.Provider("oauth2"));
    }
}
