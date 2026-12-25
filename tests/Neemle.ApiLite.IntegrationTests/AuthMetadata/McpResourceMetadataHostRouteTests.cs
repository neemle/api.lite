using System.Net;
using Microsoft.AspNetCore.Builder;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class McpResourceMetadataHostRouteTests
{
    private const string Own = "the host's own answer";

    [Theory(DisplayName = "[UC-032] [APIL-139 AC16e] a host route on the same literal path fails each GET with 500 as "
        + "an ambiguous match, mapped before or after MapApiLite")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_identical_route_fails(bool hostFirst)
    {
        var thrown = new List<string>();
        await using var host = await MetadataHost.Start(
            o => o.Auth.Mcp.Use(MetadataHost.Provider("oauth2")),
            before: app =>
            {
                Record(app, thrown);
                if (hostFirst) app.MapGet(MetadataHost.WellKnown, () => Own);
            },
            after: app =>
            {
                if (!hostFirst) app.MapGet(MetadataHost.WellKnown, () => Own);
            });
        using var client = MetadataHost.Client(host);

        using var response = await client.GetAsync(MetadataHost.WellKnown);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal(["AmbiguousMatchException"], thrown);
    }

    [Theory(DisplayName = "[UC-032] [APIL-139 AC16e] a host catch-all or parameter route that covers the path loses "
        + "to the document")]
    [InlineData("/{**path}")]
    [InlineData("/.well-known/{**rest}")]
    [InlineData("/.well-known/{document}/mcp")]
    public async Task A_wider_route_is_shadowed(string pattern)
    {
        await using var host = await MetadataHost.Start(
            o => o.Auth.Mcp.Use(MetadataHost.Provider("oauth2")),
            before: app => app.MapGet(pattern, () => Own));
        using var client = MetadataHost.Client(host);

        using var response = await client.GetAsync(MetadataHost.WellKnown);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.StartsWith("{\"resource\":", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC16e] a host route of every method on the same path loses GET to the "
        + "document and keeps the other methods")]
    public async Task A_route_of_every_method_keeps_the_rest()
    {
        await using var host = await MetadataHost.Start(
            o => o.Auth.Mcp.Use(MetadataHost.Provider("oauth2")),
            before: app => app.Map(MetadataHost.WellKnown, () => Own));
        using var client = MetadataHost.Client(host);

        using var get = await client.GetAsync(MetadataHost.WellKnown);
        using var post = await client.PostAsync(MetadataHost.WellKnown, null);

        Assert.StartsWith("{\"resource\":", await get.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(Own, await post.Content.ReadAsStringAsync());
    }

    [Fact(DisplayName = "[UC-032] [APIL-139 AC16e] with no qualifying provider the host's own route keeps answering")]
    public async Task An_own_route_stays_where_no_document_is_served()
    {
        await using var host = await MetadataHost.Start(
            o => o.Auth.Mcp.Use(MetadataHost.Provider("bearer")),
            after: app => app.MapGet(MetadataHost.WellKnown, () => Own));
        using var client = MetadataHost.Client(host);

        using var response = await client.GetAsync(MetadataHost.WellKnown);

        Assert.Equal(Own, await response.Content.ReadAsStringAsync());
    }

    private static void Record(WebApplication app, List<string> thrown)
    {
        app.Use(async (context, next) =>
        {
            try { await next(context); }
            catch (Exception e)
            {
                thrown.Add(e.GetType().Name);
                throw;
            }
        });
        app.UseRouting();
    }
}
