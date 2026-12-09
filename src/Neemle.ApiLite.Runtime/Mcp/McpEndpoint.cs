using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpEndpoint
{
    internal static void Map(IEndpointRouteBuilder app, ApiLiteMcpHostRegistration host, ApiLiteOptions options)
    {
        app.ServiceProvider.GetRequiredService<McpBaseCatalogue>().Bind(host);
        var methods = app.ServiceProvider.GetRequiredService<McpModernMethodTable>();
        app.MapPost(options.McpPath, async (HttpContext ctx) => await (await AnswerMcp(ctx, host, options, methods)).ExecuteAsync(ctx));
    }

    private static Task<IResult> AnswerMcp(
        HttpContext ctx, ApiLiteMcpHostRegistration host, ApiLiteOptions options, McpModernMethodTable methods) =>
        McpEraRouter.ServeAsync(ctx, options.Mcp.Eras, methods, Authenticate, (caller, peek) =>
            McpJsonRpc.ServeAsync(ctx, peek.Document, (method, root, id) =>
                host.Create(ctx.RequestServices).AnswerAsync(method, root, id, caller, ctx.RequestServices, options)));

    private static McpCaller? Authenticate(HttpContext ctx) =>
        ctx.RequestServices.GetService<IAuthenticator>() is not { } authenticator ? new McpCaller(null)
        : authenticator.Authenticate(ctx) is { } userId ? new McpCaller(userId)
        : null;
}
