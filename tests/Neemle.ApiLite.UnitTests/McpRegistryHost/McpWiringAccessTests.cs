using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpWiringAccessTests
{
    private static readonly string Refusal = """
        {"jsonrpc":"2.0","id":3,"result":{"isError":true,"content":[{"type":"text","text":"TEXT"}],
        "structuredContent":{"schemaVersion":1,"type":"tool_error","kind":"forbidden","message":"TEXT"}}}
        """.ReplaceLineEndings("");

    private static readonly string Forbidden = Refusal.Replace("TEXT", "Forbidden");

    private static readonly string Unauthorized = Refusal.Replace("TEXT", "Unauthorized");

    private const string Caller = "11111111-2222-3333-4444-555555555555";

    private const string Failed =
        """{"jsonrpc":"2.0","id":3,"result":{"isError":true,"content":[{"type":"text","text":"Tool execution failed"}]}}""";

    private sealed class Fixed(string? user) : IAuthenticator
    {
        public string? Authenticate(HttpContext ctx) => user;
    }

    private sealed class Recorder
    {
        internal ConcurrentQueue<string> Reached { get; } = new();

        internal int Asked { get; private set; }

        internal void Register(IMcpToolRegistry registry)
        {
            registry.Add(McpWiringProbe.Runtime("open_a", handler: Reach));
            registry.Add(McpWiringProbe.Runtime(
                "closed_auth", new McpToolSecurity(McpToolAccess.Authenticated), Reach));
            registry.Add(McpWiringProbe.Runtime(
                "closed_permission", new McpToolSecurity(McpToolAccess.Permission("things.read")), Reach));
            registry.Add(McpWiringProbe.Runtime("closed_gate", new McpToolSecurity(McpToolAccess.Public, Ask), Reach));
            registry.Add(McpWiringProbe.Runtime("open_b", handler: Reach));
        }

        private Task<string> Reach(McpToolInvocation call)
        {
            Reached.Enqueue(call.Name);
            return McpWiringProbe.Answer(call, "ran");
        }

        private Task<bool> Ask(McpToolInvocation call)
        {
            Asked++;
            return Task.FromResult(call.Caller.UserId is not null);
        }
    }

    [Theory(DisplayName = "[SEC][UC-047] an entry that is not plain Public is listed only to a caller who may call "
                          + "it and is reached only through its gate: Unauthorized for an anonymous caller; for a "
                          + "signed-in one the authorizer decides a Permission entry and the host gate a gated entry")]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_protected_entry_is_hidden_and_gated(bool signedIn, bool granted)
    {
        var authorizer = new EndpointRuntimeHarness.RecordingAuthorizer(granted);
        await using var rig = await McpWiringRig.StartAsync(services =>
        {
            services.AddSingleton<IAuthorizer>(authorizer);
            if (signedIn) services.AddSingleton<IAuthenticator>(new Fixed(Caller));
        });
        var recorder = new Recorder();
        recorder.Register(rig.Registry);

        Assert.Equal(ListedFor(signedIn, granted), await rig.ListedAsync());
        var answers = new[]
        {
            await rig.CallAsync("closed_auth"), await rig.CallAsync("closed_permission"),
            await rig.CallAsync("closed_gate"),
        };
        if (signedIn) AssertSignedIn(answers, recorder, authorizer, granted);
        else AssertAnonymous(answers, recorder, authorizer);

        var before = recorder.Reached.ToArray();
        Assert.Equal(1, recorder.Asked);
        Assert.Empty(rig.Probe.Dispatched);
        Assert.Equal("ran", McpWiringRig.Text(await rig.CallAsync("open_b")));
        Assert.Equal([.. before, "open_b"], recorder.Reached);
    }

    private static string[] ListedFor(bool signedIn, bool granted)
    {
        string[] open = ["gen_alpha", "gen_mid", "gen_zeta", "open_a", "open_b"];
        string[] closed = !signedIn ? [] : granted
            ? ["closed_auth", "closed_gate", "closed_permission"]
            : ["closed_auth", "closed_gate"];
        return [.. open.Concat(closed).Order(StringComparer.Ordinal)];
    }

    private static void AssertAnonymous(
        string[] answers, Recorder recorder, EndpointRuntimeHarness.RecordingAuthorizer authorizer)
    {
        Assert.Equal([Unauthorized, Unauthorized, Forbidden], answers);
        Assert.Empty(recorder.Reached);
        Assert.Empty(authorizer.Calls);
    }

    private static void AssertSignedIn(
        string[] answers, Recorder recorder, EndpointRuntimeHarness.RecordingAuthorizer authorizer, bool granted)
    {
        Assert.Equal(["ran", granted ? "ran" : "Forbidden", "ran"], answers.Select(McpWiringRig.Text));
        if (!granted) Assert.Equal(Forbidden, answers[1]);
        Assert.Equal(
            granted ? ["closed_auth", "closed_permission", "closed_gate"] : ["closed_auth", "closed_gate"],
            recorder.Reached);
        Assert.Equal([(Caller, "things.read"), (Caller, "things.read")], authorizer.Calls);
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

        Assert.Equal(Unauthorized, await rig.CallAsync("closed", """{"bogus":1}"""));
        Assert.Equal(Unauthorized, await rig.CallAsync("closed"));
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
                          + "stack")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_throwing_handler_answers_a_plain_tool_error(bool afterAwait)
    {
        await using var rig = await McpWiringRig.StartAsync();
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
    }

    [Fact(DisplayName = "[SEC][UC-047] without the index cache a host-registered registry is still validated and a "
                        + "throwing handler still answers the tool error")]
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
