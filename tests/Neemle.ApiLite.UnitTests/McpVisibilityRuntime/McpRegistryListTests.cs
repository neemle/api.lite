using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpRegistryListTests
{
    private static readonly string[] Everyone = [Open, RuntimeEntries.Open];

    private static readonly string[] SignedIn =
        [Open, Signed, RuntimeEntries.Open, RuntimeEntries.Signed, RuntimeEntries.Gated, RuntimeEntries.GatedGuarded];

    private static readonly string[] Permitted =
    [
        Open, Signed, Guarded, RuntimeEntries.Open, RuntimeEntries.Signed, RuntimeEntries.Guarded,
        RuntimeEntries.Gated, RuntimeEntries.GatedGuarded,
    ];

    public static TheoryData<bool, string?, string[]> Table => new()
    {
        { false, null, Everyone },
        { true, null, Everyone },
        { false, Plain, SignedIn },
        { true, Plain, SignedIn },
        { false, Granted, Permitted },
        { true, Granted, Permitted },
    };

    private static Action<IServiceCollection> Services(bool authenticated) => services =>
    {
        RuntimeFixture.Declared(services);
        services.AddSingleton<IAuthorizer, VisibilityCallers.Granting>();
        if (authenticated) services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC1 AC9] over HTTP, legacy and modern, a caller sees the generated "
                          + "and the registry tools it may call: anonymous only the Public ones, a user without the "
                          + "permission also the Authenticated ones and every entry behind a host gate, a permitted "
                          + "user all")]
    [MemberData(nameof(Table))]
    public async Task A_caller_sees_the_tools_it_may_call(bool modern, string? user, string[] expected)
    {
        McpSecurityFixtures.Reset();
        await using var rig = await RuntimeRig.StartAsync(RuntimeFixture.Registration, Services(user is not null));
        RuntimeEntries.AddAll(rig.Registry);

        var reply = await rig.ListAsync(modern, user);

        Assert.Equal(200, reply.Status);
        Assert.Equal(expected.Order(StringComparer.Ordinal), reply.Names().Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC1] an Authenticated registry entry that was unlisted before is "
                          + "listed to a signed-in caller and still not to an anonymous one")]
    [InlineData(null, false)]
    [InlineData("11111111-1111-1111-1111-111111111111", true)]
    public async Task An_authenticated_entry_is_listed_to_a_user_only(string? user, bool listed)
    {
        await using var world = new RuntimeWorld(StubAuthorizer.Granting);
        world.Registry.Add(RuntimeEntries.With(RuntimeEntries.Signed, McpToolAccess.Authenticated));

        var names = await world.NamesAsync(new VisibilityHost(Specs(), Rows()), user ?? Anonymous);

        Assert.Equal(listed, names.Contains(RuntimeEntries.Signed));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC1] a registry entry that shares a name with a generated tool is "
                        + "ignored by the list, so the generated tool's own row decides")]
    public async Task A_shadowed_entry_does_not_widen_the_list()
    {
        await using var world = new RuntimeWorld(StubAuthorizer.Granting);
        world.Registry.Add(RuntimeEntries.With(Guarded, McpToolAccess.Public));

        var names = await world.NamesAsync(VisibilityHost.Standard(), Plain);

        Assert.Equal([Open, Signed], names.Order(StringComparer.Ordinal).ToArray());
    }
}
