using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-20 P1 (Runtime, unit stage): AddApiLite, MapApiLite and the registry, called directly. The registry is
// process wide, so every test that maps runs inside Isolated: it holds the registry's own lock, empties the
// lists, and puts back what was there, so no other test sees the modules and hosts registered here.
[Trait("Layer", "Unit")]
public sealed class RuntimeApiLiteExtensionsTests
{
    private sealed class Authenticator(string? user) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => user;
    }

    private sealed class Registered(params Type[] services) : IServiceProviderIsService
    {
        public bool IsService(Type serviceType) => services.Contains(serviceType);

        public bool IsKeyedService(Type serviceType, object? serviceKey) => false;
    }

    private sealed class CustomStage : IAdmissionStage
    {
        public ValueTask<bool> AdmitAsync(HttpContext ctx) => ValueTask.FromResult(false);
    }

    private sealed class CapturingHost : McpHost
    {
        internal Guid User;

        protected override IReadOnlyList<McpToolSpec> Catalogue => [new("t.who", "who", [])];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments)
        {
            User = userId;
            return Task.FromResult(McpWire.ToolText(id, "ok"));
        }
    }

    // The smallest route builder MapGet and MapPost accept: a service provider and a list of data sources.
    private sealed class Routes(IServiceProvider services) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider { get; } = services;

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IApplicationBuilder CreateApplicationBuilder() => throw new NotSupportedException();

        internal IEnumerable<RouteEndpoint> Endpoints =>
            DataSources.SelectMany(d => d.Endpoints).OfType<RouteEndpoint>();
    }

    private interface INeeded;

    private static void Isolated(Action action)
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
            try { action(); }
            finally
            {
                modules.Clear();
                modules.AddRange(savedModules);
                hosts.Clear();
                hosts.AddRange(savedHosts);
            }
        }
    }

    private static Routes Build(
        Action<IServiceCollection>? services = null, Action<ApiLiteOptions>? options = null, bool add = true)
    {
        var collection = new ServiceCollection().AddLogging();
        if (add) collection.AddApiLite(options);
        services?.Invoke(collection);
        return new Routes(collection.BuildServiceProvider());
    }

    private static ApiLiteModule Module(
        string assembly, Action<IEndpointRouteBuilder>? map = null, ApiLiteRequirement[]? needs = null) =>
        new(assembly, map ?? (_ => { }), "\"/p\":{}", "\"S\":{}", needs ?? []);

    private static ApiLiteRequirement Needs(Type service, string by) => new(service, by);

    private static string Message(Action action) => Assert.Throws<InvalidOperationException>(action).Message;

    [Fact(DisplayName = "AddApiLite registers the options it configured and a default admission stage")]
    public void AddApiLite_registers_options_and_a_default_stage()
    {
        var configured = new ServiceCollection().AddApiLite(o => o.Title = "mine");
        var plain = new ServiceCollection().AddApiLite();
        var custom = new ServiceCollection().AddSingleton<IAdmissionStage, CustomStage>().AddApiLite();

        using var one = configured.BuildServiceProvider();
        using var two = plain.BuildServiceProvider();
        using var three = custom.BuildServiceProvider();

        Assert.Equal("mine", one.GetRequiredService<ApiLiteOptions>().Title);
        Assert.IsType<OpenAdmissionStage>(one.GetRequiredService<IAdmissionStage>());
        Assert.Equal("API", two.GetRequiredService<ApiLiteOptions>().Title);
        Assert.IsType<CustomStage>(three.GetRequiredService<IAdmissionStage>());
    }

    [Fact(DisplayName = "MapApiLite refuses to run without AddApiLite, with nothing registered, with two MCP hosts")]
    public void MapApiLite_refuses_a_bad_setup()
    {
        Isolated(() =>
        {
            Assert.Contains("without AddApiLite()", Message(() => Build(add: false).MapApiLite()));
            Assert.Contains("no generated API is registered", Message(() => Build().MapApiLite()));

            ApiLiteRegistry.RegisterMcpHost(new("asmA", "HostA", _ => new CapturingHost()));
            ApiLiteRegistry.RegisterMcpHost(new("asmB", "HostB", _ => new CapturingHost()));
            Assert.Contains(
                "more than one MCP host is registered (HostA, HostB)", Message(() => Build().MapApiLite()));
        });
    }

    [Fact(DisplayName = "MapApiLite names every service a module needs that is not registered, once, in order")]
    public void MapApiLite_names_the_missing_services()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm1", needs: [Needs(typeof(INeeded), "Things.Create")]));
            ApiLiteRegistry.Register(Module("asm2", needs: [Needs(typeof(INeeded), "Things.Read")]));

            var refused = Message(() => Build().MapApiLite());

            Assert.Contains("the generated API needs services that are not registered", refused);
            Assert.Contains(
                "- " + typeof(INeeded).FullName + ", needed by asm1: Things.Create; asm2: Things.Read.", refused);
            Assert.Contains("AddSingleton<" + typeof(INeeded).FullName + ", YourImplementation>()", refused);
        });
    }

    [Fact(DisplayName = "the missing services are those no registration answers, grouped by service, sorted by name")]
    public void Missing_groups_and_sorts()
    {
        var modules = new[]
        {
            Module("a", needs: [Needs(typeof(INeeded), "x"), Needs(typeof(IAuthenticator), "y")]),
            Module("b", needs: [Needs(typeof(INeeded), "x")]),
        };

        var all = ApiLiteExtensions.Missing(new Registered(), modules);
        var some = ApiLiteExtensions.Missing(new Registered(typeof(INeeded)), modules);
        var none = ApiLiteExtensions.Missing(new Registered(typeof(INeeded), typeof(IAuthenticator)), modules);

        Assert.Equal(2, all.Count);
        Assert.StartsWith("- Neemle.ApiLite.IAuthenticator, needed by a: y.", all[0]);
        Assert.Contains("needed by a: x; b: x.", all[1]);
        Assert.Single(some);
        Assert.Empty(none);
    }

    [Fact(DisplayName = "the OpenAPI document joins the non-empty paths and schemas of the modules")]
    public void The_document_joins_the_modules()
    {
        var modules = new[]
        {
            Module("a"),
            new ApiLiteModule("b", _ => { }, "", ""),
            new ApiLiteModule("c", _ => { }, "\"/q\":{}", "\"T\":{}"),
        };

        var document = ApiLiteExtensions.OpenApiDocument(new ApiLiteOptions { Title = "x\"y", Version = "3" }, modules);

        Assert.Equal(
            "{\"openapi\":\"3.0.3\",\"info\":{\"title\":\"x\\\"y\",\"version\":\"3\"},\"paths\":{\"/p\":{},\"/q\":{}},"
            + "\"components\":{\"schemas\":{\"S\":{},\"T\":{}}}}",
            document);
    }

    private static async Task<(int Status, string Body)> Call(Routes routes, string path, string body = "")
    {
        var endpoint = routes.Endpoints.Single(e => e.RoutePattern.RawText == path);
        var ctx = new DefaultHttpContext { RequestServices = routes.ServiceProvider };
        ctx.Request.ContentType = "application/json";
        ctx.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        ctx.Response.Body = new MemoryStream();
        await endpoint.RequestDelegate!(ctx);
        return (ctx.Response.StatusCode, Encoding.UTF8.GetString(((MemoryStream)ctx.Response.Body).ToArray()));
    }

    [Fact(DisplayName = "MapApiLite maps the modules, the document at its path and the MCP endpoint at its path")]
    public void MapApiLite_maps_everything()
    {
        Isolated(() =>
        {
            var mapped = false;
            ApiLiteRegistry.Register(Module("asm1", _ => mapped = true));
            ApiLiteRegistry.RegisterMcpHost(new("asm1", "H", _ => new CapturingHost()));
            var routes = Build(options: o => { o.OpenApiPath = "/doc"; o.McpPath = "/rpc"; o.Title = "T"; });

            Assert.Same(routes, routes.MapApiLite());

            Assert.True(mapped);
            var document = Call(routes, "/doc").GetAwaiter().GetResult();
            Assert.Equal(200, document.Status);
            Assert.Contains("\"title\":\"T\"", document.Body);
            Assert.Contains("\"/p\":{}", document.Body);
            const string request = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"ping\"}";
            var ping = Call(routes, "/rpc", request).GetAwaiter().GetResult();
            Assert.Equal(McpWire.Envelope("1", "{}"), ping.Body);
        });
    }

    [Fact(DisplayName = "without a host MapApiLite maps the document and no MCP endpoint")]
    public void MapApiLite_without_a_host_maps_no_mcp_endpoint()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm1"));
            var routes = Build();

            routes.MapApiLite();

            Assert.Equal(["/openapi.json"], routes.Endpoints.Select(e => e.RoutePattern.RawText!).ToArray());
        });
    }

    [Fact(DisplayName = "the MCP endpoint refuses a caller the authenticator rejects and names the user it accepts")]
    public void The_mcp_endpoint_authenticates()
    {
        Isolated(() =>
        {
            var host = new CapturingHost();
            ApiLiteRegistry.RegisterMcpHost(new("asm1", "H", _ => host));
            ApiLiteRegistry.Register(Module("asm1"));
            var user = Guid.NewGuid();
            const string call =
                "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"t.who\"}}";
            var rejecting = Build(s => s.AddSingleton<IAuthenticator>(new Authenticator(null)));
            var accepting = Build(s => s.AddSingleton<IAuthenticator>(new Authenticator(user.ToString())));
            rejecting.MapApiLite();
            accepting.MapApiLite();

            var refused = Call(rejecting, "/mcp", call).GetAwaiter().GetResult();
            var answered = Call(accepting, "/mcp", call).GetAwaiter().GetResult();

            Assert.Equal(401, refused.Status);
            Assert.Contains("Unauthorized", refused.Body);
            Assert.Equal(McpWire.ToolText("2", "ok"), answered.Body);
            Assert.Equal(user, host.User);
        });
    }

    [Fact(DisplayName = "a registered module or host replaces the one of the same assembly")]
    public void The_registry_keeps_one_per_assembly()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(new ApiLiteModule("asm", _ => { }, "1", "1"));
            ApiLiteRegistry.Register(new ApiLiteModule("asm", _ => { }, "2", "2"));
            ApiLiteRegistry.RegisterMcpHost(new("asm", "first", _ => new CapturingHost()));
            ApiLiteRegistry.RegisterMcpHost(new("asm", "second", _ => new CapturingHost()));

            Assert.Equal("2", Assert.Single(ApiLiteRegistry.Modules).OpenApiPaths);
            Assert.Equal("second", Assert.Single(ApiLiteRegistry.McpHosts).Host);
        });
    }
}
