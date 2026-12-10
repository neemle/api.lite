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
        // The surface list is read once, here; the step runs the providers before the router, which then asks Authenticate.
        var step = new AuthChainStep(AuthSurface.Mcp, options.Auth.Mcp.Providers, options.Auth.ProviderTimeout);
        app.MapPost(options.McpPath, async (HttpContext ctx) =>
        {
            await step.RunAsync(ctx);
            await (await AnswerMcp(ctx, host, options, methods)).ExecuteAsync(ctx);
        }).WithMetadata(step);
    }

    private static Task<IResult> AnswerMcp(
        HttpContext ctx, ApiLiteMcpHostRegistration host, ApiLiteOptions options, McpModernMethodTable methods) =>
        McpEraRouter.ServeAsync(ctx, options.Mcp.Eras, methods, Authenticate, (caller, peek) =>
            McpJsonRpc.ServeAsync(ctx, peek.Document, (method, root, id) =>
                host.Create(ctx.RequestServices).AnswerAsync(method, root, id, caller, ctx.RequestServices, options)));

    // The facade can say an anonymous caller (every provider passed); a host's own authenticator, as before, says a user or
    // refuses, and no authenticator at all is an anonymous caller.
    private static McpCaller? Authenticate(HttpContext ctx) => ctx.RequestServices.GetService<IAuthenticator>() switch
    {
        null => new McpCaller(null),
        ProviderChainAuthenticator chain => chain.Caller(ctx),
        var authenticator => authenticator.Authenticate(ctx) is { } userId ? new McpCaller(userId) : null,
    };
}
