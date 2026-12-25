using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Neemle.ApiLite.Generator;
using Neemle.ApiLite.Tests.AuthFixtures;
using static Neemle.ApiLite.Tests.EndpointRuntimeHarness;

namespace Neemle.ApiLite.Tests;

internal sealed class DelegationLiveHost : IAsyncDisposable
{
    internal const string Jwt = "jwt";
    internal const string Oidc = "oidc";
    internal const string User = "7f0f3c2e-8a52-4d0b-9c55-2b1a6d0e4f11";
    internal const string Other = "1c9b4e70-2d15-4f8a-bb0e-93a7c5d2f604";
    internal const string Alice = "alice@example.com";
    internal const string Root = "/api/v1/delegation/";
    private const string Mapped = "http://schemas.microsoft.com/identity/claims/scope";

    private const string Source = """
        using System;
        using System.Threading.Tasks;
        using Microsoft.AspNetCore.Http;
        using Neemle.ApiLite;
        using Neemle.ApiLite.Declarations;
        using Neemle.ApiLite.Validation;

        [assembly: ApiLiteModel("parcelId", typeof(Guid), typeof(DelegationLive.ParcelAccess),
            Reach = nameof(DelegationLive.ParcelAccess.Reach))]
        [assembly: System.Reflection.AssemblyMetadata("Neemle.ApiLite.ModelFreePermissions.v1", "things.read")]

        namespace DelegationLive;

        public sealed record Row(string Id);

        public static class RowView
        {
            public static string Render(Row row) => "row:" + row.Id;
        }

        public static class Marker
        {
            public static int Ran;

            public static int Reached;

            public static Task<IResult> Rest(string what)
            {
                Ran++;
                return Task.FromResult(Results.Text("ran:" + what, "text/plain"));
            }

            public static Task<Outcome<Row>> Tool(string what)
            {
                Ran++;
                return Task.FromResult(Outcome<Row>.Ok(new Row(what)));
            }
        }

        public sealed class ParcelAccess
        {
            public Task<bool> Reach(Guid caller, Guid id)
            {
                Marker.Reached++;
                return Task.FromResult(true);
            }
        }

        [ApiController("delegation")]
        public sealed class DelegationController
        {
            [Authorize] [Get("authorized")] public Task<IResult> Authorized() => Marker.Rest("authorized");

            [RequirePermission("things.read")] [Get("permitted")]
            public Task<IResult> Permitted() => Marker.Rest("permitted");

            [Get("me")] public Task<IResult> Me([CurrentUser] Guid userId) => Marker.Rest("me:" + userId);

            [Authorize] [Get("parcels/{parcelId}")]
            public Task<IResult> Parcel(Guid parcelId) => Marker.Rest("parcel");

            [Authorize]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("delegation.mine", Description = "mine", Mask = "Unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Mine() => Marker.Tool("mine");

            [RequirePermission("things.read")]
            [McpAccess(McpAccessClass.Unscoped, Reason = "fixture")]
            [McpTool("delegation.read", Description = "read", Mask = "Unavailable", View = typeof(RowView))]
            public Task<Outcome<Row>> Read() => Marker.Tool("read");
        }

        [McpToolHost]
        public partial class DelegationMcp : McpHost;
        """;

    private static readonly Lazy<(ApiLiteModule Module, ApiLiteMcpHostRegistration Mcp, Assembly Assembly)> Built =
        new(Compile);

    private LoopbackMcpHost host = null!;

    private DelegationLiveHost()
    {
    }

    internal HttpClient Client { get; private set; } = null!;

    internal IServiceProvider Services => host.Services;

    internal FakeSchemeScripts Scripts { get; } = new();

    internal List<(string Asked, AuthPrincipal Principal)> Asked { get; } = [];

    internal static int Ran => (int)Marker("Ran").GetValue(null)!;

    internal static int Reached => (int)Marker("Reached").GetValue(null)!;

    internal static async Task<DelegationLiveHost> StartAsync(
        Action<ApiLiteOptions> options, Action<IServiceCollection>? more = null, bool authentication = true)
    {
        Marker("Ran").SetValue(null, 0);
        Marker("Reached").SetValue(null, 0);
        var live = new DelegationLiveHost();
        live.Scripts.On(Jwt, context => Task.FromResult(Answer(Jwt, context)))
            .On(Oidc, context => Task.FromResult(Answer(Oidc, context)));
        live.host = await LoopbackMcpHost.StartAsync(
            services =>
            {
                if (authentication) live.Scripts.AddTo(services, Jwt, Oidc);
                services.AddHttpContextAccessor().AddApiLite(options);
                services.AddSingleton<IAuthorizer>(provider => new Authorizer(live, provider));
                services.AddSingleton(Built.Value.Assembly.GetType("DelegationLive.ParcelAccess")!);
                more?.Invoke(services);
            },
            Map);
        live.Client = new HttpClient { BaseAddress = live.host.BaseAddress, Timeout = TimeSpan.FromSeconds(30) };
        return live;
    }

    internal async Task<(int Status, string Body, string Challenge)> Get(string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        return await Send(request, token);
    }

    internal async Task<(int Status, string Body, string Challenge)> Tool(string tool, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        request.Content = new StringContent(
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool
                + "\",\"arguments\":{}}}",
            Encoding.UTF8, "application/json");
        return await Send(request, token);
    }

    internal async Task<AuthResult> Ask(IAuthenticationProvider provider, string token)
    {
        await using var scope = Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Headers.Authorization = "Bearer " + token;
        return await provider.AuthenticateAsync(context, CancellationToken.None);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await host.DisposeAsync();
    }

    private async Task<(int Status, string Body, string Challenge)> Send(HttpRequestMessage request, string token)
    {
        if (token.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();
        return ((int)response.StatusCode, body, string.Join(",", response.Headers.WwwAuthenticate));
    }

    private static AuthenticateResult Answer(string scheme, HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        return (header.Length == 0 ? "" : header["Bearer ".Length..]) switch
        {
            "" => AuthenticateResult.NoResult(),
            "rejected" => AuthenticateResult.Fail("rejected"),
            "boom" => throw new InvalidOperationException("boom"),
            "unauthenticated" => FakeSchemeScripts.Success(
                scheme, new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", User)]))),
            var token => FakeSchemeScripts.Success(scheme, Claims(token)),
        };
    }

    private static (string, string)[] Claims(string token) => token switch
    {
        "good" =>
        [
            ("sub", User), ("scope", "read write"), ("aud", """["api://a","api://b"]"""), ("role", "admin"),
        ],
        "named" => [(ClaimTypes.NameIdentifier, User), ("sub", Other), (Mapped, "read write"), ("aud", "api://a")],
        "other" => [("sub", Other), ("scp", """["read","write"]""")],
        "alice" => [("sub", Alice), ("uid", User)],
        "nosubject" => [("scope", "read")],
        "blank" => [("sub", " ")],
        "badscp" => [("sub", User), ("scp", "[1]")],
        "badaud" => [("sub", User), ("aud", "[")],
        "surrogate" => [("sub", User), ("scp", """["\ud800"]""")],
        _ => throw new ArgumentOutOfRangeException(nameof(token), token, "unknown token"),
    };

    private static FieldInfo Marker(string field) =>
        Built.Value.Assembly.GetType("DelegationLive.Marker")!.GetField(field)!;

    private static (ApiLiteModule, ApiLiteMcpHostRegistration, Assembly) Compile()
    {
        var name = "DelegationLive" + Guid.NewGuid().ToString("N");
        var references = GeneratorCompileHarness.PlatformReferencesWith(
            new[] { "Neemle.ApiLite.Runtime.dll", "Neemle.ApiLite.Tests.dll" }
                .Select(file => Path.Combine(AppContext.BaseDirectory, file)));
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(name, Source, references, uniqueName: false),
            new ApiGenerator(), new McpToolGenerator(), new ValidationGenerator(), new JsonCodecGenerator(),
            new OpenApiGenerator(), new RegistrationGenerator());
        AssertNoErrors("generator", run.Diagnostics);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        return Alone(
            (modules, hosts) =>
            {
                RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
                return (modules.Single(m => m.Assembly == name), hosts.Single(h => h.Assembly == name), assembly);
            });
    }

    private static void Map(WebApplication app) => Alone(
        (modules, hosts) =>
        {
            modules.Add(Built.Value.Module);
            hosts.Add(Built.Value.Mcp);
            return app.MapApiLite();
        });

    private static T Alone<T>(Func<List<ApiLiteModule>, List<ApiLiteMcpHostRegistration>, T> action)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var registry = typeof(ApiLiteRegistry);
        var gate = (System.Threading.Lock)registry.GetField("Gate", flags)!.GetValue(null)!;
        var modules = (List<ApiLiteModule>)registry.GetField("modules", flags)!.GetValue(null)!;
        var hosts = (List<ApiLiteMcpHostRegistration>)registry.GetField("mcpHosts", flags)!.GetValue(null)!;
        lock (gate)
        {
            var saved = (Modules: modules.ToArray(), Hosts: hosts.ToArray());
            modules.Clear();
            hosts.Clear();
            try
            {
                return action(modules, hosts);
            }
            finally
            {
                modules.Clear();
                modules.AddRange(saved.Modules);
                hosts.Clear();
                hosts.AddRange(saved.Hosts);
            }
        }
    }

    private sealed class Authorizer(DelegationLiveHost live, IServiceProvider services) : IAuthorizer
    {
        public Task<bool> HasPermissionAsync(string userId, string permission)
        {
            var context = services.GetRequiredService<IHttpContextAccessor>().HttpContext!;
            live.Asked.Add((userId + "|" + permission, ChainStash.Read(context)!.Principal!));
            return Task.FromResult(true);
        }
    }
}
