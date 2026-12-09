using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;

namespace Neemle.ApiLite.Tests;

internal sealed class McpWiringProbe
{
    internal static readonly IReadOnlyList<McpToolSpec> Generated =
    [
        McpRegistryFixtures.Spec("gen_mid", "generated mid"),
        McpRegistryFixtures.Spec("gen_alpha", "generated alpha", new McpToolArgumentSpec("id", "string", true, null)),
        McpRegistryFixtures.Spec("gen_zeta", "generated zeta"),
    ];

    internal static readonly IReadOnlyList<string> GeneratedNames = ["gen_mid", "gen_alpha", "gen_zeta"];

    internal McpWiringProbe() =>
        Registration = new("apil79.wiring", nameof(McpWiringProbe), _ => new Host(this));

    internal ApiLiteMcpHostRegistration Registration { get; }

    internal IReadOnlyList<McpToolSpec> Catalogue { get; set; } = Generated;

    internal ConcurrentQueue<string> Dispatched { get; } = new();

    internal string? NeedsUser { get; set; }

    internal Action? OnAuthenticationAsked { get; set; }

    internal Action? OnSchemasRead { get; set; }

    internal static McpRuntimeTool Runtime(
        string name, McpToolSecurity? security = null, Func<McpToolInvocation, Task<string>>? handler = null,
        params McpToolArgumentSpec[] args) =>
        new(
            new McpToolSpec(name, "runtime " + name, args), null, security ?? McpRegistryFixtures.Open(),
            handler ?? (call => Answer(call, "runtime " + call.Name)));

    internal static Task<string> Answer(McpToolInvocation call, string text) =>
        Task.FromResult(McpWire.ToolText(call.RpcId, text));

    internal static void Isolated(Action action)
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

    private sealed class Host(McpWiringProbe probe) : McpHost
    {
        protected override IReadOnlyList<McpToolSpec> Catalogue => probe.Catalogue;

        protected override IReadOnlyDictionary<string, string> OutputSchemas
        {
            get
            {
                probe.OnSchemasRead?.Invoke();
                return new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["gen_alpha"] = "{\"type\":\"object\"}",
                };
            }
        }

        protected override bool RequiresAuthentication(string tool)
        {
            probe.OnAuthenticationAsked?.Invoke();
            return tool == probe.NeedsUser;
        }

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments)
        {
            probe.Dispatched.Enqueue(name);
            return Task.FromResult(McpWire.ToolText(id, "generated " + name));
        }
    }
}
