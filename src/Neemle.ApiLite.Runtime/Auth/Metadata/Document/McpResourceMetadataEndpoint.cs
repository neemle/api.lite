using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;

namespace Neemle.ApiLite;

internal static class McpResourceMetadataEndpoint
{
    private const string CachePolicy = "public, max-age=3600";

    internal static void Map(
        IEndpointRouteBuilder app, McpResourceUrls? urls, IReadOnlyList<AuthSchemeDescriptor> advertised)
    {
        if (urls is null || advertised.Count == 0) return;
        var document = McpResourceMetadataDocument.Write(urls.Resource, advertised);
        var atOriginRoot = RoutePatternFactory.Parse(urls.MetadataPath);
        app.MapGet(urls.MetadataPath, (HttpContext ctx) => Serve(ctx, document))
            .AllowAnonymous()
            .Add(endpoint => ((RouteEndpointBuilder)endpoint).RoutePattern = atOriginRoot);
    }

    private static Task Serve(HttpContext ctx, byte[] document)
    {
        var response = ctx.Response;
        if (ctx.Request.Path.Value!.EndsWith('/'))
        {
            response.StatusCode = StatusCodes.Status404NotFound;
            return Task.CompletedTask;
        }

        response.ContentType = "application/json";
        response.ContentLength = document.Length;
        response.Headers.CacheControl = CachePolicy;
        return response.Body.WriteAsync(document, ctx.RequestAborted).AsTask();
    }
}
