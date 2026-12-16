using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpHookScopeTests
{
    private const string Shared = "public";
    private const string PerCaller = "private";

    private static ApiLiteMcpHostRegistration AllPublic() =>
        Registration(Specs(Open, Bare), Rows((Open, Public), (Bare, Public)));

    private static Action<IServiceCollection> With(IMcpVisibilityHook? hook) => services =>
    {
        services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
        if (hook is not null) services.AddSingleton(hook);
    };

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC5] over HTTP with a hook registered and EVERY descriptor Public the "
                        + "modern list and server/discover answer cacheScope private")]
    public async Task A_hook_makes_a_public_catalogue_private()
    {
        await using var rig = await RuntimeRig.StartAsync(AllPublic(), With(StubHook.Removing("none")));

        var list = await rig.ModernAsync("tools/list", Plain);
        var discover = await rig.ModernAsync("server/discover", Plain);

        Assert.Equal((PerCaller, PerCaller), (list.Scope(), discover.Scope()));
        Assert.Equal([Bare, Open], list.Names().Order(StringComparer.Ordinal).ToArray());
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC5] a hook that cannot be built still counts as a hook: the modern "
                        + "list is private and keeps the Public tools")]
    public async Task A_hook_that_cannot_be_built_still_counts()
    {
        await using var rig = await RuntimeRig.StartAsync(
            AllPublic(),
            services => services.AddSingleton<IMcpVisibilityHook>(
                _ => throw new InvalidOperationException(Failures.Secret)));

        var list = await rig.ModernAsync("tools/list", null);

        Assert.Equal(PerCaller, list.Scope());
        Assert.Equal([Bare, Open], list.Names().Order(StringComparer.Ordinal).ToArray());
        Assert.DoesNotContain(Failures.Secret, list.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC5] over HTTP without a hook and with EVERY descriptor Public the "
                        + "modern list and server/discover answer cacheScope public")]
    public async Task No_hook_and_all_public_is_public()
    {
        await using var rig = await RuntimeRig.StartAsync(AllPublic(), With(null));

        var list = await rig.ModernAsync("tools/list", Plain);
        var discover = await rig.ModernAsync("server/discover", Plain);

        Assert.Equal((Shared, Shared), (list.Scope(), discover.Scope()));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC5] over HTTP two principals with a hook that hides a tool from one "
                        + "get different lists and both answers say private")]
    public async Task Two_principals_get_different_private_lists()
    {
        var hook = StubHook.Keeping((caller, name) => !(name == Bare && caller.UserId == Plain));
        await using var rig = await RuntimeRig.StartAsync(AllPublic(), With(hook));

        var hidden = await rig.ModernAsync("tools/list", Plain);
        var shown = await rig.ModernAsync("tools/list", Granted);

        Assert.Equal([Open], hidden.Names());
        Assert.Equal([Bare, Open], shown.Names().Order(StringComparer.Ordinal).ToArray());
        Assert.Equal((PerCaller, PerCaller), (hidden.Scope(), shown.Scope()));
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC5] the scope follows the registration of the hook: a catalogue that "
                        + "was public is private as soon as a hook is registered, the descriptors unchanged")]
    public async Task The_hook_alone_changes_the_scope()
    {
        await using var plain = await RuntimeRig.StartAsync(AllPublic(), With(null));
        await using var hooked = await RuntimeRig.StartAsync(AllPublic(), With(StubHook.Removing("none")));

        var before = (await plain.ModernAsync("tools/list", Plain)).Scope();
        var after = (await hooked.ModernAsync("tools/list", Plain)).Scope();

        Assert.Equal((Shared, PerCaller), (before, after));
    }
}
