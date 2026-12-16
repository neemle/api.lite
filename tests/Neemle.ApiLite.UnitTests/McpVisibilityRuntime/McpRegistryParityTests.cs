using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpRegistryParityTests
{
    private const string Tool = "rt.tool";

    private const string Arguments = """{"text":"x"}""";

    public static TheoryData<string, string, string, bool, bool> Table => new()
    {
        { "public, anonymous", "open", Anonymous, true, false },
        { "public, signed in", "open", Plain, true, false },
        { "authenticated, anonymous", "signed", Anonymous, false, true },
        { "authenticated, signed in", "signed", Plain, true, false },
        { "permission, anonymous", "guarded", Anonymous, false, true },
        { "permission, lacks it", "guarded", Plain, false, true },
        { "permission, holds it", "guarded", Granted, true, false },
        { "host gate that admits users, anonymous", "gate-users", Anonymous, false, true },
        { "host gate that admits users, signed in", "gate-users", Plain, true, false },
        { "host gate that refuses, signed in (listed, the call may still refuse)", "gate-none", Plain, true, true },
    };

    private static McpRuntimeTool Entry(string kind) => kind switch
    {
        "signed" => RuntimeEntries.With(Tool, McpToolAccess.Authenticated),
        "guarded" => RuntimeEntries.With(Tool, McpToolAccess.Permission(Needed)),
        "gate-users" => RuntimeEntries.With(
            Tool, McpToolAccess.Public, call => Task.FromResult(McpVisibility.UserOf(call.Caller) != Guid.Empty)),
        "gate-none" => RuntimeEntries.With(Tool, McpToolAccess.Public, _ => Task.FromResult(false)),
        _ => RuntimeEntries.With(Tool, McpToolAccess.Public),
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC2] over ten descriptor and caller rows of registry entries the "
                          + "list decision (Listed with security.Access and 'has a host gate') and the call decision "
                          + "(the registry gate) agree; an entry behind a host gate is listed to a user whose call "
                          + "the gate may still refuse")]
    [MemberData(nameof(Table))]
    public async Task The_list_and_the_call_decide_alike(
        string label, string kind, string caller, bool listed, bool refused)
    {
        McpSecurityFixtures.Reset();
        await using var world = new RuntimeWorld(StubAuthorizer.Granting);
        world.Registry.Add(Entry(kind));
        var host = new VisibilityHost(Specs(), Rows());

        var names = await world.NamesAsync(host, caller);
        var answer = McpSecurityHarness.Read(await world.CallAsync(host, caller, Tool, Arguments));

        Assert.True(names.Contains(Tool) == listed, label + ": listed " + string.Join(",", names));
        Assert.True(answer.IsError == refused, label + ": the call answered " + answer.Wire);
        Assert.Equal(refused ? 0 : 1, McpSecurityFixtures.Ran);
    }
}
