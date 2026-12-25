using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite.Tests;

internal static class MetadataHost
{
    internal const string WellKnown = "/.well-known/oauth-protected-resource/mcp";

    internal static Task<LoopbackMcpHost> Start(
        Action<ApiLiteOptions> configure, Action<WebApplication>? before = null, Action<WebApplication>? after = null,
        Action<IServiceCollection>? services = null, ApiLiteMcpHostRegistration? mcpHost = null) =>
        StartMapped(
            configure,
            app =>
            {
                before?.Invoke(app);
                app.MapApiLite();
                after?.Invoke(app);
            },
            services, mcpHost);

    internal static Task<LoopbackMcpHost> StartMapped(
        Action<ApiLiteOptions> configure, Action<WebApplication> map, Action<IServiceCollection>? services = null,
        ApiLiteMcpHostRegistration? mcpHost = null) =>
        LoopbackMcpHost.StartAsync(
            collection =>
            {
                services?.Invoke(collection);
                collection.AddApiLite(options =>
                {
                    options.PublicBaseUrl = "https://api.example";
                    configure(options);
                });
            },
            app => Registered(
                mcpHost ?? new ApiLiteMcpHostRegistration("apil139", nameof(EmptyHost), _ => new EmptyHost()),
                () => map(app)));

    internal static HttpClient Client(LoopbackMcpHost host) =>
        new() { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };

    internal static AuthSchemeDescriptor Descriptor(string kind) => kind switch
    {
        "oauth2" => OAuth2(),
        "bearer+metadata" => new AuthSchemeDescriptor("only", OpenApiSecuritySchemeObject.Http("bearer"))
        {
            ResourceMetadata = new ResourceMetadata(),
        },
        "apiKey" => new AuthSchemeDescriptor(
            "only", OpenApiSecuritySchemeObject.ApiKey(AuthParameterLocation.Header, "X-Key")),
        _ => new AuthSchemeDescriptor("only", OpenApiSecuritySchemeObject.Http("bearer")),
    };

    internal static Described Provider(string kind, AuthResult? answer = null) =>
        new(Descriptor(kind), answer ?? AuthResult.Anonymous());

    private static AuthSchemeDescriptor OAuth2()
    {
        var flow = new OAuthFlow(
            OAuthFlowKind.ClientCredentials, null, "https://as.example/token", new Dictionary<string, string>());
        return new AuthSchemeDescriptor("only", OpenApiSecuritySchemeObject.OAuth2([flow]))
        {
            ResourceMetadata = new ResourceMetadata
            {
                AuthorizationServers = ["https://as.example"],
                ScopesSupported = ["read", "write"],
            },
        };
    }

    private static void Registered(ApiLiteMcpHostRegistration registration, Action map)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var registry = typeof(ApiLiteRegistry);
        var gate = (System.Threading.Lock)registry.GetField("Gate", flags)!.GetValue(null)!;
        var modules = (List<ApiLiteModule>)registry.GetField("modules", flags)!.GetValue(null)!;
        var hosts = (List<ApiLiteMcpHostRegistration>)registry.GetField("mcpHosts", flags)!.GetValue(null)!;
        lock (gate)
        {
            var savedModules = modules.ToArray();
            var savedHosts = hosts.ToArray();
            modules.Clear();
            hosts.Clear();
            hosts.Add(registration);
            try { map(); }
            finally
            {
                modules.Clear();
                modules.AddRange(savedModules);
                hosts.Clear();
                hosts.AddRange(savedHosts);
            }
        }
    }

    internal sealed class Described(AuthSchemeDescriptor descriptor, AuthResult answer) : IAuthenticationProvider
    {
        public string Name => descriptor.Name;

        public AuthSchemeDescriptor Descriptor => descriptor;

        public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken) =>
            Task.FromResult(answer);
    }

    private sealed class EmptyHost : McpHost;
}
