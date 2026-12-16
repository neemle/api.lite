using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpVisibilityHookTests
{
    private static McpHost Host() => VisibilityHost.Standard();

    private static string[] Ordered(params string[] names) => [.. names.Order(StringComparer.Ordinal)];

    private static async Task<string[]> ListAsync(string caller, params IMcpVisibilityHook[] hooks)
    {
        await using var world = new RuntimeWorld(StubAuthorizer.Granting, hooks);
        RuntimeEntries.AddAll(world.Registry);
        return Ordered(await world.NamesAsync(Host(), caller));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC4] a registered hook removes a listed tool, generated or registry")]
    public async Task A_hook_removes_tools()
    {
        var names = await ListAsync(Granted, StubHook.Removing(Signed, RuntimeEntries.Guarded));

        Assert.Equal(
            Ordered(Open, Guarded, RuntimeEntries.Open, RuntimeEntries.Signed, RuntimeEntries.Gated,
                RuntimeEntries.GatedGuarded),
            names);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC4] a hook that names a tool the caller may not see, a tool that does "
                        + "not exist, and every tool again adds nothing: the added names are absent and nothing "
                        + "is thrown")]
    public async Task A_hook_cannot_add_a_tool()
    {
        var plain = await ListAsync(Plain, StubHook.Adding(Guarded, RuntimeEntries.Guarded, "ghost.tool"));

        Assert.Equal(
            Ordered(Open, Signed, RuntimeEntries.Open, RuntimeEntries.Signed, RuntimeEntries.Gated,
                RuntimeEntries.GatedGuarded),
            plain);
        Assert.DoesNotContain("ghost.tool", plain);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC4] a hook is shown exactly the list the access filter left, in "
                        + "ordinal order, and several hooks each see what the one before kept")]
    public async Task A_hook_sees_the_filtered_list()
    {
        var first = StubHook.Removing(Open);
        var second = StubHook.Removing("none");

        await ListAsync(Plain, first, second);

        var all = Ordered(
            Open, Signed, RuntimeEntries.Gated, RuntimeEntries.GatedGuarded, RuntimeEntries.Open,
            RuntimeEntries.Signed);
        Assert.Equal(new[] { all }, first.Shown);
        Assert.Equal(new[] { all.Where(name => name != Open).ToArray() }, second.Shown);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC4] a hook that throws any exception type leaves exactly the tools "
                          + "open to every caller (Public rows and Public registry entries without a host gate), "
                          + "the list still answers, and no exception text or type name is on the wire")]
    [MemberData(nameof(Types))]
    public async Task A_throwing_hook_leaves_only_the_public_tools(string type)
    {
        await using var world = new RuntimeWorld(StubAuthorizer.Granting, [StubHook.Throwing(Failures.Of(type))]);
        RuntimeEntries.AddAll(world.Registry);

        var wire = await world.ListAsync(Host(), Granted);

        Assert.Equal([RuntimeEntries.Open, Open], VisibilityCallers.NamesOf(wire));
        Assert.DoesNotContain(Failures.Secret, wire, StringComparison.Ordinal);
        Assert.DoesNotContain(type, wire, StringComparison.Ordinal);
    }

    public static TheoryData<string> Types => Failures.Types;

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC4] a hook that returns null breaks its contract and is treated as a "
                        + "failed hook: only the Public tools remain")]
    public async Task A_null_answer_leaves_only_the_public_tools()
    {
        var names = await ListAsync(Granted, StubHook.Returning(null));

        Assert.Equal([RuntimeEntries.Open, Open], names);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC4] one hook that fails among several leaves only the Public tools, "
                        + "a hook after it is not asked")]
    public async Task A_failing_hook_among_several_fails_closed()
    {
        var after = StubHook.Removing(Open);

        var names = await ListAsync(Granted, StubHook.Throwing(Failures.Of(nameof(Exception))), after);

        Assert.Equal([RuntimeEntries.Open, Open], names);
        Assert.Empty(after.Shown);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC4] a failed hook also removes a tool that has no access row: only "
                        + "what is known to be open to every caller stays")]
    public async Task A_failed_hook_removes_a_tool_without_a_row()
    {
        var host = new VisibilityHost(Specs(Open, Bare), Rows((Open, Public)));
        await using var world = new RuntimeWorld(hooks: [StubHook.Throwing(Failures.Of(nameof(Exception)))]);

        Assert.Equal([Open], await world.NamesAsync(host, Granted));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC4] a hook that cannot even be built fails closed: the list still "
                        + "answers with the Public tools and the exception text is not on the wire")]
    public async Task A_hook_that_cannot_be_built_fails_closed()
    {
        await using var world = new RuntimeWorld(
            StubAuthorizer.Granting,
            configure: services => services.AddSingleton<IMcpVisibilityHook>(
                _ => throw new InvalidOperationException(Failures.Secret)));
        RuntimeEntries.AddAll(world.Registry);

        var wire = await world.ListAsync(Host(), Granted);

        Assert.Equal([RuntimeEntries.Open, Open], VisibilityCallers.NamesOf(wire));
        Assert.DoesNotContain(Failures.Secret, wire, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC4] the hook is given the token of the request and cancellation of "
                        + "the REQUEST aborts the list instead of falling back to the Public tools")]
    public async Task A_cancelled_request_aborts_the_list()
    {
        using var source = new CancellationTokenSource();
        var hook = new StubHook((_, _, token) =>
        {
            source.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyCollection<string>>([]);
        });
        await using var world = new RuntimeWorld(StubAuthorizer.Granting, [hook], source.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => world.ListAsync(Host(), Granted));
    }
}
