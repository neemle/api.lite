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
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IAdmissionStage, OpenAdmissionStage>();
        // The IAuthenticator of a host that has none of its own: it reads what the awaited provider step stashed. A host
        // registration before or after this call is the one in force.
        services.TryAddSingleton<IAuthenticator, ProviderChainAuthenticator>();
        services.TryAddSingleton(new FacadeRegistration(services));
        // An MCP tool call reaches the admission stage with the request it belongs to, through the accessor.
        services.TryAddSingleton<IHttpContextAccessor, HttpContextAccessor>();
        McpServices.Add(services);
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

        var refused = AuthStartup.Refusals(options.Auth, modules, hosts);
        if (refused.Count > 0)
            throw new InvalidOperationException(
                "Neemle.ApiLite: the authentication providers cannot start:\n" + string.Join("\n", refused.Select(r => "- " + r)));

        var registered = new FacadeAwareServiceCheck(
            services.GetRequiredService<IServiceProviderIsService>(), services.GetRequiredService<FacadeRegistration>());
        var missing = Missing(registered, modules, hosts, options.Auth);
        if (missing.Count > 0)
            throw new InvalidOperationException(
                "Neemle.ApiLite: the generated API needs services that are not registered, and none has a default:\n"
                + string.Join("\n", missing));

        // Every generated REST endpoint is mapped through one group that carries the awaited provider step and its marker.
        var step = new AuthChainStep(AuthSurface.Rest, options.Auth.Rest.Providers, options.Auth.ProviderTimeout);
        var rest = app.MapGroup("");
        rest.AddEndpointFilter(step);
        rest.WithMetadata(step);
        foreach (var module in modules) module.MapEndpoints(rest);

        var document = OpenApiDocument(options, modules);
        app.MapGet(options.OpenApiPath, (HttpContext ctx) => Results.Text(document, "application/json").ExecuteAsync(ctx));

        if (hosts.Count == 1) McpEndpoint.Map(app, hosts[0], options);
        return app;
    }

    internal static IReadOnlyList<string> Missing(
        IServiceProviderIsService registered, IReadOnlyList<ApiLiteModule> modules,
        IReadOnlyList<ApiLiteMcpHostRegistration>? hosts = null, ApiLiteAuthOptions? auth = null) =>
    [
        .. modules
            .SelectMany(m => m.Requires.Select(r => (m.Assembly, r, Surface: AuthSurface.Rest)))
            .Concat((hosts ?? []).SelectMany(h => (h.Requires ?? []).Select(r => (h.Assembly, r, Surface: AuthSurface.Mcp))))
            .Where(x => !registered.IsService(x.r.Service) && !ProvidedBy(auth, x.r, x.Surface))
            .GroupBy(x => x.r.Service.FullName, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"- {g.Key}, needed by {string.Join("; ", g.Select(x => $"{x.Assembly}: {x.r.NeededBy}").Distinct(StringComparer.Ordinal))}. "
                + $"Register an implementation, for example builder.Services.AddSingleton<{g.Key}, YourImplementation>()"
                + ProviderHint(auth, g.Select(x => (x.r, x.Surface)))),
    ];

    private static bool ProvidedBy(ApiLiteAuthOptions? auth, ApiLiteRequirement requirement, AuthSurface surface) =>
        auth is not null && AuthStartup.Alternative(requirement, surface) is { } provided && auth.On(provided).HasProviders;

    private static string ProviderHint(ApiLiteAuthOptions? auth, IEnumerable<(ApiLiteRequirement Requirement, AuthSurface Surface)> unmet)
    {
        if (auth is null) return "";
        var surfaces = unmet.Select(x => AuthStartup.Alternative(x.Requirement, x.Surface)).OfType<AuthSurface>()
            .Distinct().Order().ToList();
        return surfaces.Count == 0
            ? ""
            : ", or add an IAuthenticationProvider with " + string.Join(" or ", surfaces.Select(s => $"options.Auth.{s}.Use(provider)"));
    }

    internal static string OpenApiDocument(ApiLiteOptions options, IReadOnlyList<ApiLiteModule> modules)
    {
        static string Joined(IEnumerable<string> parts) => string.Join(",", parts.Where(p => p.Length > 0));
        return "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"" + McpWire.J(options.Title) + "\",\"version\":\""
            + McpWire.J(options.Version) + "\"},\"paths\":{" + Joined(modules.Select(m => m.OpenApiPaths))
            + "},\"components\":{\"schemas\":{" + Joined(modules.Select(m => m.OpenApiSchemas)) + "}}}";
    }
}
