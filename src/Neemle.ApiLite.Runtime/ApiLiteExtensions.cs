using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Neemle.ApiLite;

public static class ApiLiteExtensions
{
    public static IServiceCollection AddApiLite(this IServiceCollection services, Action<ApiLiteOptions>? configure = null)
    {
        var options = new ApiLiteOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.TryAddSingleton<IAdmissionStage, OpenAdmissionStage>();
        // An MCP tool call reaches the admission stage with the request it belongs to, through the accessor.
        services.TryAddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        return services;
    }

    public static IEndpointRouteBuilder MapApiLite(this IEndpointRouteBuilder app)
    {
        var services = app.ServiceProvider;
        var options = services.GetService<ApiLiteOptions>()
            ?? throw new InvalidOperationException(
                "Neemle.ApiLite: MapApiLite() was called without AddApiLite(); call builder.Services.AddApiLite() before builder.Build()");
        var modules = ApiLiteRegistry.Modules;
        var hosts = ApiLiteRegistry.McpHosts;
        if (modules.Count == 0 && hosts.Count == 0)
            throw new InvalidOperationException(
                "Neemle.ApiLite: no generated API is registered. The generators run in a project that references the "
                + "Neemle.ApiLite package directly and declares at least one [ApiController] class");
        if (hosts.Count > 1)
            throw new InvalidOperationException(
                "Neemle.ApiLite: more than one MCP host is registered (" + string.Join(", ", hosts.Select(h => h.Host))
                + "); MapApiLite serves exactly one");

        var missing = Missing(services.GetRequiredService<IServiceProviderIsService>(), modules, hosts);
        if (missing.Count > 0)
            throw new InvalidOperationException(
                "Neemle.ApiLite: the generated API needs services that are not registered, and none has a default:\n"
                + string.Join("\n", missing));

        foreach (var module in modules) module.MapEndpoints(app);

        var document = OpenApiDocument(options, modules);
        app.MapGet(options.OpenApiPath, (HttpContext ctx) => Results.Text(document, "application/json").ExecuteAsync(ctx));

        if (hosts.Count == 1)
        {
            var host = hosts[0];
            app.MapPost(options.McpPath, async (HttpContext ctx) => await (await AnswerMcp(ctx, host, options)).ExecuteAsync(ctx));
        }
        return app;
    }

    internal static IReadOnlyList<string> Missing(
        IServiceProviderIsService registered, IReadOnlyList<ApiLiteModule> modules,
        IReadOnlyList<ApiLiteMcpHostRegistration>? hosts = null) =>
    [
        .. modules
            .SelectMany(m => m.Requires.Select(r => (m.Assembly, r)))
            .Concat((hosts ?? []).SelectMany(h => (h.Requires ?? []).Select(r => (h.Assembly, r))))
            .Where(x => !registered.IsService(x.r.Service))
            .GroupBy(x => x.r.Service.FullName, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"- {g.Key}, needed by {string.Join("; ", g.Select(x => $"{x.Assembly}: {x.r.NeededBy}").Distinct(StringComparer.Ordinal))}. "
                + $"Register an implementation, for example builder.Services.AddSingleton<{g.Key}, YourImplementation>()"),
    ];

    internal static string OpenApiDocument(ApiLiteOptions options, IReadOnlyList<ApiLiteModule> modules)
    {
        static string Joined(IEnumerable<string> parts) => string.Join(",", parts.Where(p => p.Length > 0));
        return "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"" + McpWire.J(options.Title) + "\",\"version\":\""
            + McpWire.J(options.Version) + "\"},\"paths\":{" + Joined(modules.Select(m => m.OpenApiPaths))
            + "},\"components\":{\"schemas\":{" + Joined(modules.Select(m => m.OpenApiSchemas)) + "}}}";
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
