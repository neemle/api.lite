using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.CodeAnalysis;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Integration")]
public sealed class DiscoveryHttpTests : IAsyncLifetime
{
    private const string Caller = "44444444-4444-4444-4444-444444444444";

    private const string Source = """
        using System.Threading.Tasks;
        using Neemle.ApiLite;

        namespace DiscoveredOverHttp;

        public static class Shown
        {
            public static string Render(string value) => value;
        }

        [ApiController("parcels")]
        public sealed class ParcelsController
        {
            [McpTool("parcel.read", Description = "read a parcel", Mask = "gone", View = typeof(Shown))]
            [Get("{id}")]
            public Task<Outcome<string>> Read(string id) => Task.FromResult(Outcome<string>.Ok(id));
        }

        [McpToolHost]
        public partial class ParcelHost : McpHost;
        """;

    private const string Discovered =
        """{"jsonrpc":"2.0","id":1,"result":{"resultType":"complete","supportedVersions":["2026-07-28","2025-"""
        + """06-18"],"capabilities":{"tools":{"listChanged":true}},"ttlMs":60000,"cacheScope":"public","_meta":{"io."""
        + """modelcontextprotocol/serverInfo":{"name":"parcels","version":"4.5.6"}}}}""";

    private static readonly Lazy<ApiLiteMcpHostRegistration> Built = new(Build);

    private LoopbackMcpHost host = null!;
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        var registration = Built.Value;
        host = await LoopbackMcpHost.StartAsync(
            services => services
                .AddApiLite(options =>
                {
                    options.McpServerName = "parcels";
                    options.Version = "4.5.6";
                    options.Mcp.Eras = McpEras.Both;
                })
                .AddSingleton<IAuthenticator, SecHeaderAuthenticator>(),
            app => Isolated(() =>
            {
                ApiLiteRegistry.RegisterMcpHost(registration);
                app.MapApiLite();
            }));
        client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await host.DisposeAsync();
    }

    [Fact(DisplayName = "[UC-040] [APIL-93 AC1] over HTTP, as MapApiLite maps it, server/discover answers the golden "
                        + "result")]
    public async Task Discover_over_http()
    {
        var reply = await PostAsync("server/discover", Caller);

        Assert.Equal(200, reply.Status);
        GoldenJson.AssertByteExact(Discovered, reply.Body);
    }

    [Fact(DisplayName = "[UC-040][UC-047] [APIL-93 AC2] over HTTP a generated tool is listed with no registration "
                        + "line, and a runtime tool joins the next list in its ordinal place")]
    public async Task Generated_and_runtime_tools_over_http()
    {
        var before = await PostAsync("tools/list", Caller);
        host.Services.GetRequiredService<IMcpToolRegistry>().Add(new McpRuntimeTool(
            new McpToolSpec("alarm.raise", "raise", []), null, new McpToolSecurity(McpToolAccess.Public),
            call => Task.FromResult(McpWire.ToolText(call.RpcId, "raised"))));
        var after = await PostAsync("tools/list", Caller);

        Assert.Equal((200, 200), (before.Status, after.Status));
        Assert.DoesNotContain("alarm.raise", before.Body, StringComparison.Ordinal);
        var raise = after.Body.IndexOf("\"name\":\"alarm.raise\"", StringComparison.Ordinal);
        var read = after.Body.IndexOf("\"name\":\"parcel.read\"", StringComparison.Ordinal);
        Assert.True(raise > 0 && raise < read, after.Body);
    }

    [Theory(DisplayName = "[SEC][UC-040] [APIL-93 AC7] over HTTP a caller the authenticator refuses gets 401 before "
                          + "any discover or list result")]
    [InlineData("server/discover")]
    [InlineData("tools/list")]
    public async Task A_refused_caller_over_http(string method)
    {
        var refused = await PostAsync(method, user: null);

        Assert.Equal((401, """{"error":"Unauthorized"}"""), refused);
    }

    private async Task<(int Status, string Body)> PostAsync(string method, string? user)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent(
                ModernMeta.Complete($$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}"}"""), Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Add("MCP-Protocol-Version", "2026-07-28");
        request.Headers.Add("Mcp-Method", method);
        if (user is not null) request.Headers.Add(SecHeaderAuthenticator.Header, user);
        using var response = await client.SendAsync(request);
        return ((int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static ApiLiteMcpHostRegistration Build()
    {
        var run = GeneratorCompileHarness.Run(
            GeneratorCompileHarness.Compile(
                "DiscoveredOverHttp", Source, GeneratorCompileHarness.PlatformReferences()),
            new ApiGenerator(), new OpenApiGenerator(), new McpToolGenerator(), new RegistrationGenerator(),
            new JsonCodecGenerator(), new ValidationGenerator());
        Assert.DoesNotContain(run.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        var assembly = GeneratorCompileHarness.EmitAndLoad(run);
        ApiLiteMcpHostRegistration? registration = null;
        Isolated(() =>
        {
            RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
            registration = Assert.Single(ApiLiteRegistry.McpHosts);
        });
        return registration!;
    }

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
            try
            {
                action();
            }
            finally
            {
                modules.Clear();
                modules.AddRange(savedModules);
                hosts.Clear();
                hosts.AddRange(savedHosts);
            }
        }
    }
}
