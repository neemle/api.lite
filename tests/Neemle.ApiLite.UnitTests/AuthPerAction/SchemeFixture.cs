using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Neemle.ApiLite.Tests.AuthFixtures;

namespace Neemle.ApiLite.Tests;

// A provider that knows its caller by one header: X-Cred names it, or it passes. It counts its calls, so a row can
// say that a provider outside an action's list was never asked.
internal sealed class HeaderProvider(
    string name, string? principalScheme = null, bool advertised = false) : IAuthenticationProvider
{
    internal const string Header = "X-Cred";

    private int calls;

    public string Name { get; } = name;

    public AuthSchemeDescriptor Descriptor { get; } = new(name, OpenApiSecuritySchemeObject.Http("bearer"))
    {
        ResourceMetadata = advertised ? new ResourceMetadata { ScopesSupported = [name + ".read"] } : null,
    };

    public int Calls => Volatile.Read(ref calls);

    public Task<AuthResult> AuthenticateAsync(HttpContext context, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref calls);
        return Task.FromResult(context.Request.Headers[Header].ToString() == Name
            ? AuthResult.Authenticated(
                new AuthPrincipal(SchemeFixture.Subject, principalScheme ?? Name, CredentialKind.Bearer))
            : AuthResult.Anonymous());
    }
}

// One generated module and MCP host whose actions and tools restrict their caller (APIL-137).
internal static class SchemeFixture
{
    internal const string Subject = "11111111-1111-1111-1111-111111111111";

    internal const string Controllers = """
        [ApiController("sch")]
        public class SchemeController
        {
            private static Task<Microsoft.AspNetCore.Http.IResult> Ran() =>
                Task.FromResult(Microsoft.AspNetCore.Http.Results.Text("ran", "text/plain"));

            [Authorize(Scheme = "key")]
            [Get("key")]
            public Task<Microsoft.AspNetCore.Http.IResult> Key() => Ran();

            [Authorize(Scheme = "key,jwt")]
            [Get("pair")]
            public Task<Microsoft.AspNetCore.Http.IResult> Pair() => Ran();

            [Authorize]
            [Get("any")]
            public Task<Microsoft.AspNetCore.Http.IResult> Any() => Ran();

            [Get("open")]
            public Task<Microsoft.AspNetCore.Http.IResult> Open() => Ran();

            [Authorize(Scheme = "key")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("sch.key", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> KeyTool() => Act.Run();

            [Authorize(Scheme = "jwt")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("sch.jwt", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> JwtTool() => Act.Run();

            [Authorize(Scheme = "key,jwt")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("sch.pair", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> PairTool() => Act.Run();

            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("sch.any", Description = "d", Mask = "m", View = typeof(ThingView), Serialized = typeof(SecJson))]
            public Task<Outcome<Thing>> AnyTool() => Act.Run();
        }
        """;

    private static readonly Lazy<McpSecurityHarness.Built> Built = new(() =>
        PortedDeclaredFixtures.LoadAll(McpSecurityHarness.DeclaredVariant(Controllers), "Scheme"));

    internal static async Task<WebApplication> StartAsync(Action<ApiLiteOptions> options)
    {
        var built = Built.Value;
        var module = ApiLiteRegistry.Modules.Single(m => m.Assembly == built.Assembly.GetName().Name);
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddApiLite(options);
        var app = builder.Build();
        RegistryAlone.Run((modules, hosts) =>
        {
            modules.Add(module);
            hosts.Add(built.Registration);
            app.MapApiLite();
            return 0;
        });
        await app.StartAsync();
        return app;
    }
}
