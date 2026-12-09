using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpWiringAccessTests
{
    private static readonly string Forbidden = """
        {"jsonrpc":"2.0","id":3,"result":{"isError":true,"content":[{"type":"text","text":"Forbidden"}],
        "structuredContent":{"schemaVersion":1,"type":"tool_error","kind":"forbidden","message":"Forbidden"}}}
        """.ReplaceLineEndings("");

    private const string Failed =
        """{"jsonrpc":"2.0","id":3,"result":{"isError":true,"content":[{"type":"text","text":"Tool execution failed"}]}}""";

    private sealed class Fixed(string? user) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => user;
    }

    private sealed class Sink : ILoggerProvider, ILogger
    {
        internal ConcurrentQueue<(LogLevel Level, string Text, Exception? Failure)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) =>
            categoryName == typeof(McpHost).FullName ? this : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue((logLevel, formatter(state, exception), exception));

        public void Dispose()
        {
        }
    }

    [Theory(DisplayName = "[SEC][UC-047] an entry that is not plain Public is neither listed nor reached: Forbidden "
                          + "for an anonymous and for a signed-in caller")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_protected_entry_is_hidden_and_forbidden(bool signedIn)
    {
        await using var rig = await McpWiringRig.StartAsync(services =>
        {
            if (signedIn)
                services.AddSingleton<IAuthenticator>(new Fixed("11111111-2222-3333-4444-555555555555"));
        });
        var reached = new ConcurrentQueue<string>();
        var asked = 0;
        Task<string> Reach(McpToolInvocation call)
        {
            reached.Enqueue(call.Name);
            return McpWiringProbe.Answer(call, "ran");
        }

        rig.Registry.Add(McpWiringProbe.Runtime("open_a", handler: Reach));
        rig.Registry.Add(McpWiringProbe.Runtime(
            "closed_auth", new McpToolSecurity(McpToolAccess.Authenticated), Reach));
        rig.Registry.Add(McpWiringProbe.Runtime(
            "closed_permission", new McpToolSecurity(McpToolAccess.Permission("things.read")), Reach));
        rig.Registry.Add(McpWiringProbe.Runtime(
            "closed_gate",
            new McpToolSecurity(McpToolAccess.Public, _ =>
            {
                asked++;
                return Task.FromResult(true);
            }),
            Reach));
        rig.Registry.Add(McpWiringProbe.Runtime("open_b", handler: Reach));

        Assert.Equal(["gen_alpha", "gen_mid", "gen_zeta", "open_a", "open_b"], await rig.ListedAsync());
        foreach (var name in new[] { "closed_auth", "closed_permission", "closed_gate" })
            Assert.Equal(Forbidden, await rig.CallAsync(name));
        Assert.Empty(reached);
        Assert.Equal(0, asked);
        Assert.Empty(rig.Probe.Dispatched);
        Assert.Equal("ran", McpWiringRig.Text(await rig.CallAsync("open_b")));
        Assert.Equal(["open_b"], reached);
    }

    [Fact(DisplayName = "[SEC][UC-047] a protected entry is refused before its arguments are read, so a refusal says "
                        + "nothing about its schema")]
    public async Task A_protected_entry_is_refused_before_validation()
    {
        await using var rig = await McpWiringRig.StartAsync();
        var asked = 0;
        rig.Probe.OnAuthenticationAsked = () => asked++;
        rig.Registry.Add(McpWiringProbe.Runtime(
            "closed", new McpToolSecurity(McpToolAccess.Authenticated),
            args: new McpToolArgumentSpec("secret_name", "string", true, null)));

        Assert.Equal(Forbidden, await rig.CallAsync("closed", """{"bogus":1}"""));
        Assert.Equal(Forbidden, await rig.CallAsync("closed"));
        Assert.Equal(0, asked);
    }

    [Fact(DisplayName = "[SEC][UC-047] the host's own authentication requirement also holds for a Public entry")]
    public async Task The_hosts_requirement_holds_for_a_runtime_tool()
    {
        await using var rig = await McpWiringRig.StartAsync();
        var ran = 0;
        rig.Probe.NeedsUser = "run";
        rig.Registry.Add(McpWiringProbe.Runtime("run", handler: call =>
        {
            ran++;
            return McpWiringProbe.Answer(call, "ran");
        }));

        Assert.Equal("Unauthorized", McpWiringRig.Text(await rig.CallAsync("run")));
        Assert.Equal(0, ran);
    }

    [Fact(DisplayName = "[SEC][UC-047] a runtime entry under a generated tool's name is ignored: the generated spec is "
                        + "listed and the host's dispatch answers, never the entry")]
    public async Task A_generated_tool_stands_over_an_entry_of_its_name()
    {
        var registry = new InMemoryMcpToolRegistry(() => []);
        var ran = 0;
        Task<string> Reach(McpToolInvocation call)
        {
            ran++;
            return McpWiringProbe.Answer(call, "taken over");
        }

        registry.Add(McpWiringProbe.Runtime("gen_mid", handler: Reach));
        registry.Add(McpWiringProbe.Runtime("gen_zeta", new McpToolSecurity(McpToolAccess.Authenticated), Reach));
        await using var rig = await McpWiringRig.StartAsync(services => services.AddSingleton<IMcpToolRegistry>(registry));

        var listed = await rig.ListAsync();

        Assert.Equal(["gen_alpha", "gen_mid", "gen_zeta"], await rig.ListedAsync());
        Assert.Contains("\"description\":\"generated mid\"", listed);
        Assert.Contains("\"description\":\"generated zeta\"", listed);
        Assert.Equal("generated gen_mid", McpWiringRig.Text(await rig.CallAsync("gen_mid")));
        Assert.Equal("generated gen_zeta", McpWiringRig.Text(await rig.CallAsync("gen_zeta")));
        Assert.Equal(0, ran);
    }

    [Theory(DisplayName = "[SEC][UC-047] a throwing handler answers a tool error with no exception text, type or "
                          + "stack, and the failure is logged")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_throwing_handler_answers_a_plain_tool_error(bool afterAwait)
    {
        var sink = new Sink();
        await using var rig = await McpWiringRig.StartAsync(services => services.AddSingleton<ILoggerProvider>(sink));
        var failure = new InvalidOperationException("secret-detail");
        rig.Registry.Add(McpWiringProbe.Runtime("broken", handler: async call =>
        {
            if (afterAwait) await Task.Yield();
            throw failure;
        }));
        rig.Registry.Add(McpWiringProbe.Runtime("broken_at_once", handler: _ => throw failure));

        foreach (var name in new[] { "broken", "broken_at_once" })
        {
            var answer = await rig.CallAsync(name);

            Assert.Equal(Failed, answer);
            Assert.DoesNotContain("secret-detail", answer);
            Assert.DoesNotContain("InvalidOperationException", answer);
        }

        Assert.Equal(
            [
                (LogLevel.Error, "MCP runtime tool broken failed", failure),
                (LogLevel.Error, "MCP runtime tool broken_at_once failed", failure),
            ],
            sink.Entries);
    }

    [Fact(DisplayName = "[SEC][UC-047] without a logger factory and without the index cache a host-registered "
                        + "registry is still validated and a throwing handler still answers the tool error")]
    public async Task A_bare_provider_is_served_the_same()
    {
        var registry = McpRegistryFixtures.Registry();
        registry.Add(McpWiringProbe.Runtime(
            "broken", handler: _ => throw new InvalidOperationException("secret-detail"),
            args: new McpToolArgumentSpec("n", "integer", true, null)));
        var probe = new McpWiringProbe();
        var services = new ServiceCollection().AddSingleton<IMcpToolRegistry>(registry).BuildServiceProvider();

        async Task<string> Call(string arguments)
        {
            using var request = JsonDocument.Parse(
                $$$"""{"params":{"name":"broken","arguments":{{{arguments}}}}}""");
            return await probe.Registration.Create(services).AnswerAsync(
                "tools/call", request.RootElement, "3", new McpCaller(null), services, new ApiLiteOptions());
        }

        Assert.Contains("Missing required argument", McpWiringRig.Text(await Call("{}")));
        Assert.Equal(Failed, await Call("""{"n":1}"""));
    }
}
