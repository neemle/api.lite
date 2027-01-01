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
                "Neemle.ApiLite: MapApiLite() was called without AddApiLite(); call builder.Services.AddApiLite() "
                + "before builder.Build()");
        var (modules, hosts) = Registrations();
        // A disabled protocol is dropped here: it has no route, requirement or path, so nothing of it is checked.
        var protocols = ApiLiteRegistry.ProtocolModules.Where(p => p.Enabled(options))
            .OrderBy(p => p.Assembly, StringComparer.Ordinal).ThenBy(p => p.Surface).ToList();
        var registered = Require(services, options, modules, hosts, protocols);

        // A host that registered an IAuthenticator and configured no surface is the provider "bearer" on every surface
        // (UC-034); its authenticator is asked lazily, not walked.
        if (options.Auth.LegacyApplies && registered.IsService(typeof(IAuthenticator))) options.Auth.SeedLegacy();

        var document = ServedDocument(options, modules);
        var surface = ResponseHeaderSet.Surface(app, options.ResponseHeaders);

        MapRest(surface, options, modules);
        surface.MapGet(
            options.OpenApiPath, (HttpContext ctx) => Results.Text(document, "application/json").ExecuteAsync(ctx));

        if (hosts.Count == 1) McpEndpoint.Map(surface, hosts[0], options);
        var mapping = new ProtocolMapping(surface, options, options.Auth);
        foreach (var protocol in protocols) protocol.Map(mapping);
        return app;
    }

    private static (IReadOnlyList<ApiLiteModule> Modules, IReadOnlyList<ApiLiteMcpHostRegistration> Hosts)
        Registrations()
    {
        var modules = ApiLiteRegistry.Modules;
        var hosts = ApiLiteRegistry.McpHosts;
        if (modules.Count == 0 && hosts.Count == 0)
            throw new InvalidOperationException(
                "Neemle.ApiLite: no generated API is registered. The generators run in a project that references "
                + "the Neemle.ApiLite package directly and declares at least one [ApiController] class");
        if (hosts.Count > 1)
            throw new InvalidOperationException(
                "Neemle.ApiLite: more than one MCP host is registered (" + string.Join(", ", hosts.Select(h => h.Host))
                + "); MapApiLite serves exactly one");
        return (modules, hosts);
    }

    // Everything that stops start-up, in the order it is reported. The answer is the service check it asked with.
    private static FacadeAwareServiceCheck Require(
        IServiceProvider services, ApiLiteOptions options, IReadOnlyList<ApiLiteModule> modules,
        IReadOnlyList<ApiLiteMcpHostRegistration> hosts, IReadOnlyList<ApiLiteProtocolModule> protocols)
    {
        var refused = AspNetDelegationStartup.Refusals(
            options.Auth, services, AuthStartup.Refusals(options.Auth, modules, hosts, protocols));
        Refuse("the authentication providers cannot start", [.. refused.Select(r => "- " + r)]);

        var registered = new FacadeAwareServiceCheck(
            services.GetRequiredService<IServiceProviderIsService>(),
            services.GetRequiredService<FacadeRegistration>());
        Refuse(
            "the generated API needs services that are not registered, and none has a default",
            Missing(registered, modules, hosts, options.Auth, protocols));
        Refuse("two registrations claim one path", PathClashes(options, protocols));
        return registered;
    }

    private static void Refuse(string what, IReadOnlyList<string> lines)
    {
        if (lines.Count > 0)
            throw new InvalidOperationException($"Neemle.ApiLite: {what}:\n" + string.Join("\n", lines));
    }

    // One line per path that more than one protocol registration claims, naming each. One registration may name its
    // path twice (a GET beside a POST). Routing ignores case and a slash at either end.
    private static IReadOnlyList<string> PathClashes(
        ApiLiteOptions options, IReadOnlyList<ApiLiteProtocolModule> protocols) =>
    [
        .. protocols
            .SelectMany(p => p.Paths(options)
                .Select(path => "/" + path.Trim('/'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(path => (Path: path, By: $"{p.Surface} of {p.Assembly}")))
            .GroupBy(claim => claim.Path, StringComparer.OrdinalIgnoreCase)
            .Where(path => path.Count() > 1)
            .Select(path => $"- {path.Key}, claimed by {string.Join(" and ", path.Select(claim => claim.By))}"),
    ];

    // Every generated REST endpoint is mapped through one group that carries the awaited provider step and its marker.
    private static void MapRest(
        IEndpointRouteBuilder surface, ApiLiteOptions options, IReadOnlyList<ApiLiteModule> modules)
    {
        var step = new AuthChainStep(
            AuthSurface.Rest, options.Auth.Rest.Providers, options.Auth.ProviderTimeout, walksAlongsideHost: !options.Auth.LegacyApplies);
        var rest = surface.MapGroup("");
        rest.AddEndpointFilter(step);
        rest.WithMetadata(step);
        foreach (var module in modules) module.MapEndpoints(rest);
    }

    internal static IReadOnlyList<string> Missing(
        IServiceProviderIsService registered, IReadOnlyList<ApiLiteModule> modules,
        IReadOnlyList<ApiLiteMcpHostRegistration>? hosts = null, ApiLiteAuthOptions? auth = null,
        IReadOnlyList<ApiLiteProtocolModule>? protocols = null) =>
    [
        .. modules
            .SelectMany(m => m.Requires.Select(r => (m.Assembly, r, Surface: AuthSurface.Rest)))
            .Concat((hosts ?? [])
                .SelectMany(h => (h.Requires ?? []).Select(r => (h.Assembly, r, Surface: AuthSurface.Mcp))))
            .Concat((protocols ?? []).SelectMany(p => p.Requires.Select(r => (p.Assembly, r, p.Surface))))
            .Where(x => x.r.Schemes is null)
            .Select(x => (x.Assembly, x.r, x.Surface, Present: registered.IsService(x.r.Service)))
            .Select(x => (x.Assembly, x.r, x.Surface, x.Present, Declined: x.Present && DeclinesLegacy(auth, x.r)))
            .Where(x => (!x.Present || x.Declined) && !ProvidedBy(auth, x.r, x.Surface))
            .GroupBy(x => (Service: Spelled(x.r.Service), x.Declined))
            .OrderBy(g => g.Key.Service, StringComparer.Ordinal)
            .Select(g => $"- {g.Key.Service}, needed by "
                + string.Join("; ", g.Select(x => $"{x.Assembly}: {x.r.NeededBy}").Distinct(StringComparer.Ordinal))
                + ". "
                + (g.Key.Declined
                    ? DeclinedHint(g.Select(x => x.Surface))
                    : "Register an implementation, for example "
                        + $"builder.Services.AddSingleton<{g.Key.Service}, YourImplementation>()"
                        + ProviderHint(auth, g.Select(x => (x.r, x.Surface))))),
    ];

    // The words C# reserves, each between spaces: a name that is one of them is written with @, which reflection leaves
    // off. One constant and no table, because the runtime keeps no static collection (APIL-185).
    private const string ReservedWords =
        " abstract as base bool break byte case catch char checked class const continue decimal default delegate do "
        + "double else enum event explicit extern false finally fixed float for foreach goto if implicit in int "
        + "interface internal is lock long namespace new null object operator out override params private protected "
        + "public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true "
        + "try typeof uint ulong unchecked unsafe ushort using virtual void volatile while ";

    // A service as a C# type expression. FullName is one, reserved words apart, for a type that is no constructed
    // generic; a constructed one it writes with arity marks and assembly-qualified arguments.
    private static string Spelled(Type service) =>
        service.IsConstructedGenericType ? Written(service) : Escaped(service.FullName!);

    private static string Escaped(string name) =>
        string.Join('.', name.Split('.').Select(part => string.Join('+', part.Split('+').Select(Word))));

    private static string Word(string name) =>
        ReservedWords.Contains(" " + name + " ", StringComparison.Ordinal) ? "@" + name : name;

    private static string Written(Type type)
    {
        if (type.IsArray) return Written(type.GetElementType()!) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        var levels = new Stack<Type>();
        for (Type? level = type; level is not null; level = level.DeclaringType) levels.Push(level);
        var arguments = type.GetGenericArguments();
        var used = 0;
        var names = new List<string>();
        foreach (var level in levels)
        {
            var own = arguments[used..level.GetGenericArguments().Length];
            used += own.Length;
            var name = Word(level.Name.Split('`')[0]);
            names.Add(own.Length == 0 ? name : name + "<" + string.Join(", ", own.Select(Written)) + ">");
        }

        var space = new[] { type.Namespace }.Where(part => part is not null).Select(part => Escaped(part!));
        return string.Join(".", space.Concat(names));
    }

    // The registered IAuthenticator serves a surface only while no surface is configured: with any one configured the
    // others do not inherit it (UC-029), whether the configuration was Use, UseRegisteredAuthenticator or None.
    private static bool DeclinesLegacy(ApiLiteAuthOptions? auth, ApiLiteRequirement requirement) =>
        auth is not null && requirement.Service == typeof(IAuthenticator) && !auth.LegacyApplies;

    private static string DeclinedHint(IEnumerable<AuthSurface> surfaces)
    {
        var named = surfaces.Distinct().Order().ToList();
        return "It is registered, but a registered IAuthenticator serves a surface only while no surface is configured, and "
            + string.Join(" and ", named.Select(s => $"Auth.{s}")) + (named.Count == 1 ? " is" : " are") + " not. Call "
            + string.Join(" or ", named.Select(s => $"options.Auth.{s}.UseRegisteredAuthenticator()"))
            + " to use it there, or add an IAuthenticationProvider with "
            + string.Join(" or ", named.Select(s => $"options.Auth.{s}.Use(provider)"));
    }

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
        var (paths, schemas) = SchemaNameMerge.Apply(modules);
        return "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"" + McpWire.J(options.Title) + "\",\"version\":\""
            + McpWire.J(options.Version) + "\"},\"paths\":{" + RestPaths(options, paths)
            + "},\"components\":{" + RestSecurityJson.SchemesMember(options.Auth.Rest.Providers)
            + "\"schemas\":{" + Joined(schemas) + "}}}";
    }

    private static string ServedDocument(ApiLiteOptions options, IReadOnlyList<ApiLiteModule> modules)
    {
        SecurityDeclarationCheck.Require(
            RestPaths(options, SchemaNameMerge.Apply(modules).Paths), options.Auth.Rest.Providers);
        return OpenApiDocument(options, modules);
    }

    private static string RestPaths(ApiLiteOptions options, IReadOnlyList<string> paths) =>
        SecuritySubstitution.Apply(PathItemMerge.Apply(Joined(paths)), options.Auth.Rest.Providers);

    private static string Joined(IEnumerable<string> parts) => string.Join(",", parts.Where(p => p.Length > 0));
}
