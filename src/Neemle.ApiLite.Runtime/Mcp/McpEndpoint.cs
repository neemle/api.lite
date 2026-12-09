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
        app.MapPost(options.McpPath, async (HttpContext ctx) => await (await AnswerMcp(ctx, host, options)).ExecuteAsync(ctx));
    }

    private static async Task<IResult> AnswerMcp(HttpContext ctx, ApiLiteMcpHostRegistration host, ApiLiteOptions options)
    {
        var services = ctx.RequestServices;
        string? userId = null;
        if (services.GetService<IAuthenticator>() is { } authenticator)
        {
            userId = authenticator.Authenticate(ctx);
            if (userId is null) return ApiHelpers.Unauthorized();
        }

        if (!ctx.Request.HasJsonContentType())
            return ApiHelpers.Error(StatusCodes.Status415UnsupportedMediaType, "request body must be JSON");

        var caller = new McpCaller(userId);
        return await McpJsonRpc.ServeAsync(ctx, (method, root, id) =>
            host.Create(services).AnswerAsync(method, root, id, caller, services, options));
    }
}
