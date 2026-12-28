using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal static class McpEndpoint
{
    internal static void Map(IEndpointRouteBuilder app, ApiLiteMcpHostRegistration host, ApiLiteOptions options)
    {
        var urls = McpResourceUrls.CheckStartUp(options);
        app.ServiceProvider.GetRequiredService<McpBaseCatalogue>().Bind(host);
        McpEventSeed.Register(app.ServiceProvider, host, options);
        var methods = app.ServiceProvider.GetRequiredService<McpModernMethodTable>();
        // The surface list is read once, here; the step runs the providers before the router, which then asks Authenticate.
        var providers = options.Auth.Mcp.Providers;
        var step = new AuthChainStep(
            AuthSurface.Mcp, providers, options.Auth.ProviderTimeout, walksAlongsideHost: !options.Auth.LegacyApplies)
        {
            Challenges = new ProviderChallenges(providers, urls),
        };
        McpResourceMetadataEndpoint.Map(app, urls, McpResourceUrls.Advertised(options));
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

    // The facade can say an anonymous caller (every provider passed) and carries the principal; a host's own authenticator
    // reaches here through the facade too (the step swapped the request's services), so anything else is refused, and no
    // authenticator at all is an anonymous caller.
    internal static McpCaller? Authenticate(HttpContext ctx) => ctx.RequestServices.GetService<IAuthenticator>() switch
    {
        null => new McpCaller(null),
        ProviderChainAuthenticator chain => chain.Caller(ctx),
        _ => null,
    };
}
