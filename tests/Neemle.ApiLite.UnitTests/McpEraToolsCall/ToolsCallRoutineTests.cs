using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

// AC2 (one routine) and AC6 (stateless).
[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed partial class ToolsCallRoutineTests
{
    private static string RuntimeRoot =>
        Path.GetDirectoryName(LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Neemle.ApiLite.Runtime.csproj"))!;

    [Fact(DisplayName = "[APIL-163] AC2 the modern and the legacy handler reach the host's dispatcher once each, through the "
                        + "one call routine")]
    public async Task Each_era_dispatches_once()
    {
        var host = new CountingHost();
        await using var rig = await ToolsCallRig.StartAsync(new("apil163.counting", nameof(CountingHost), _ => host));

        var modern = await rig.ModernAsync(1, "count.it");
        Assert.Equal(["count.it"], host.Dispatched);
        var legacy = await rig.LegacyAsync(2, "count.it");

        Assert.Equal(["count.it", "count.it"], host.Dispatched);
        Assert.Contains("counted", modern.Body, StringComparison.Ordinal);
        Assert.Contains("counted", legacy.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-163] AC2 the call routine is invoked from exactly two places, the legacy answer and the modern "
                        + "handler, and the era code holds no argument validation, gate or dispatch code of its own")]
    public void The_library_holds_one_call_routine_and_two_callers()
    {
        var sources = Directory.GetFiles(RuntimeRoot, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .ToDictionary(file => Path.GetRelativePath(RuntimeRoot, file), File.ReadAllText);

        var hostCalls = sources.Where(x => CallSite().IsMatch(x.Value)).Select(x => x.Key).Order().ToArray();
        var routine = sources["McpHost.cs"];

        Assert.Equal(
            [Path.Combine("Mcp", "Era", "McpModernToolsCall.cs")],
            hostCalls.Where(file => file != "McpHost.cs"));
        Assert.Single(Regex.Matches(routine, @"internal async Task<string> Call\("));
        Assert.Single(Regex.Matches(routine, @"=> Call\(request, id, caller, services, LegacyUnknownTool\)"));
        Assert.Single(Regex.Matches(sources[Path.Combine("Mcp", "Era", "McpModernToolsCall.cs")], @"\.Call\("));
        foreach (var (file, text) in sources.Where(x => x.Key.StartsWith(Path.Combine("Mcp", "Era") + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            foreach (var word in new[]
                     {
                         "Dispatch(", "ValidateShape", "ValidateValues", "RefusedBeforeDispatch", "RequiresAuthentication",
                         "NeedsUser", "McpRuntimeCall", "McpGateAdapter", "McpRegistryGate", "McpPermission", "IAuthorizer",
                     })
                Assert.False(text.Contains(word, StringComparison.Ordinal), $"{file} holds {word}");
    }

    [Fact(DisplayName = "[APIL-163] AddApiLite registers the modern tools/call handler in the method table, and no other "
                        + "method")]
    public void The_services_register_the_modern_tools_call_handler()
    {
        using var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();
        var table = provider.GetRequiredService<McpModernMethodTable>();

        Assert.True(table.TryGet("tools/call", out var handler));
        Assert.Equal((McpModernHandler)McpModernToolsCall.HandleAsync, handler);
        foreach (var method in new[] { "tools/list", "server/discover", "initialize", "ping" })
            Assert.False(table.TryGet(method, out _), method);
    }

    [Fact(DisplayName = "[APIL-163] AC6 two identical modern calls answer the same bytes, on either era no answer carries a "
                        + "session header, and nothing is remembered between calls")]
    public async Task Modern_calls_are_stateless()
    {
        await using var rig = await ToolsCallRig.StartAsync(LegacyPinHost.Registration);

        var first = await rig.ModernAsync(5, "pin_zeta", """{"text":"same"}""");
        var other = await rig.ModernAsync(6, "pin_mid");
        var second = await rig.ModernAsync(5, "pin_zeta", """{"text":"same"}""");
        var legacy = await rig.LegacyAsync(5, "pin_zeta", """{"text":"same"}""");

        Assert.Equal(first.Body, second.Body);
        Assert.Equal(first.Headers, second.Headers);
        foreach (var reply in new[] { first, other, second, legacy })
            Assert.DoesNotContain(reply.Headers, header => header.Contains("session", StringComparison.OrdinalIgnoreCase));
    }

    [Fact(DisplayName = "[APIL-163] AC6 the modern handler's source never names a session")]
    public void The_modern_handler_names_no_session()
    {
        var text = File.ReadAllText(LibraryTree.Path("src", "Neemle.ApiLite.Runtime", "Mcp", "Era", "McpModernToolsCall.cs"));

        Assert.DoesNotContain("session", text, StringComparison.OrdinalIgnoreCase);
    }

    // A call of the routine through a receiver: McpHost.AnswerAsync reaches it unqualified, inside the class.
    [GeneratedRegex(@"\.Call\(", RegexOptions.CultureInvariant)]
    private static partial Regex CallSite();

    private sealed class CountingHost : McpHost
    {
        internal List<string> Dispatched { get; } = [];

        protected override IReadOnlyList<McpToolSpec> Catalogue { get; } = [new("count.it", "Counts the dispatches.", [])];

        protected override Task<string>? Dispatch(
            string name, IServiceProvider services, McpCaller caller, string id, Guid userId, JsonElement arguments,
            CancellationToken cancellationToken)
        {
            Dispatched.Add(name);
            return Task.FromResult(McpWire.ToolText(id, "counted"));
        }
    }
}
