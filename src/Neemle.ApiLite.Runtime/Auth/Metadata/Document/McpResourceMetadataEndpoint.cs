using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Neemle.ApiLite;

internal static class McpResourceMetadataEndpoint
{
    private const string CachePolicy = "public, max-age=3600";

    internal static bool IsAdvertised(AuthSchemeDescriptor descriptor) =>
        descriptor
            is { Kind: AuthSchemeKind.OAuth2 or AuthSchemeKind.OpenIdConnect } or { ResourceMetadata: not null };

    internal static void Map(
        IEndpointRouteBuilder app, McpResourceUrls? urls, IReadOnlyList<IAuthenticationProvider> providers)
    {
        if (urls is null) return;
        var described = providers.Select(provider => provider.Descriptor);
        var advertised = described.Where(IsAdvertised).ToArray();
        if (advertised.Length == 0) return;
        var document = McpResourceMetadataDocument.Write(urls.Resource, advertised);
        app.MapGet(urls.MetadataPath, (HttpContext ctx) => Serve(ctx, document)).AllowAnonymous();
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
