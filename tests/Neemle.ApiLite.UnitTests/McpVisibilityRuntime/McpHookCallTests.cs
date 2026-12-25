using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpHookCallTests
{
    private static async Task<RuntimeRig> StartAsync(IMcpVisibilityHook hook, bool authenticated = true)
    {
        McpSecurityFixtures.Reset();
        var rig = await RuntimeRig.StartAsync(
            RuntimeFixture.Registration,
            services =>
            {
                RuntimeFixture.Declared(services);
                services.AddSingleton<IAuthorizer, VisibilityCallers.Granting>().AddSingleton(hook);
                if (authenticated) services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
            });
        RuntimeEntries.AddAll(rig.Registry);
        return rig;
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3 AC4] a tool the hook removed from the list is refused "
                          + "'Forbidden' on tools/call too, with valid or malformed arguments, generated or "
                          + "registry, both eras, and the action and the handler never run")]
    [InlineData(false, Open, RuntimeFixture.Valid)]
    [InlineData(true, Open, RuntimeFixture.Malformed)]
    [InlineData(false, RuntimeEntries.Open, RuntimeFixture.Valid)]
    [InlineData(true, RuntimeEntries.Open, RuntimeFixture.Malformed)]
    public async Task A_removed_tool_is_refused(bool modern, string tool, string arguments)
    {
        await using var rig = await StartAsync(StubHook.Removing(Open, RuntimeEntries.Open));

        var reply = await rig.CallAsync(modern, Plain, tool, arguments);

        Assert.True(reply.IsToolError(), reply.Body);
        Assert.Equal("Forbidden", reply.Text());
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC4] a tool the hook keeps is called as before, and the hook is "
                          + "asked with the one name being called")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_kept_tool_runs(bool modern)
    {
        var hook = StubHook.Removing(Open);
        await using var rig = await StartAsync(hook);

        var reply = await rig.CallAsync(modern, Plain, Signed, RuntimeFixture.Valid);

        Assert.False(reply.IsToolError(), reply.Body);
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.Equal(new[] { new[] { Signed } }, hook.Shown);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-164 AC4] an anonymous caller of a tool the hook removed is refused "
                        + "'Unauthorized', not 'Forbidden'")]
    public async Task An_anonymous_caller_is_unauthorized()
    {
        await using var rig = await StartAsync(StubHook.Removing(Open), authenticated: false);

        var reply = await rig.CallAsync(modern: true, null, Open, RuntimeFixture.Valid);

        Assert.Equal("Unauthorized", reply.Text());
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Fact(DisplayName = "[SEC][UC-031] a caller whose subject is not a GUID is refused a removed Public tool "
                        + "'Forbidden', never 'Unauthorized'")]
    public async Task A_subject_that_is_not_a_guid_is_forbidden()
    {
        await using var rig = await StartAsync(StubHook.Removing(Open));

        var reply = await rig.CallAsync(modern: true, NotAGuid, Open, RuntimeFixture.Valid);

        Assert.Equal("Forbidden", reply.Text());
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC4] when the hook throws any exception type only the tools open to "
                          + "every caller can still be called: a Public tool runs, an Authenticated one is refused "
                          + "'Forbidden', the text is not on the wire")]
    [MemberData(nameof(Types))]
    public async Task A_throwing_hook_leaves_only_public_calls(string type)
    {
        await using var rig = await StartAsync(StubHook.Throwing(Failures.Of(type)));

        var open = await rig.CallAsync(modern: true, Plain, Open, RuntimeFixture.Valid);
        var signed = await rig.CallAsync(modern: true, Plain, Signed, RuntimeFixture.Valid);
        var entry = await rig.CallAsync(modern: false, Plain, RuntimeEntries.Signed, RuntimeFixture.Valid);

        Assert.False(open.IsToolError(), open.Body);
        Assert.Equal(("Forbidden", "Forbidden"), (signed.Text(), entry.Text()));
        Assert.Equal(1, McpSecurityFixtures.Ran);
        Assert.DoesNotContain(Failures.Secret, signed.Body + entry.Body, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC4] when a second hook fails after the first removed a Public tool, "
                          + "the tool does not come back: it is absent from the legacy list and refused on tools/call, "
                          + "for any exception type of the second hook")]
    [MemberData(nameof(Types))]
    public async Task A_failing_second_hook_does_not_restore_what_the_first_removed(string type)
    {
        McpSecurityFixtures.Reset();
        await using var rig = await RuntimeRig.StartAsync(
            RuntimeFixture.Registration,
            services =>
            {
                RuntimeFixture.Declared(services);
                services.AddSingleton<IAuthorizer, VisibilityCallers.Granting>()
                    .AddSingleton<IAuthenticator, SecHeaderAuthenticator>()
                    .AddSingleton<IMcpVisibilityHook>(StubHook.Removing(Open))
                    .AddSingleton<IMcpVisibilityHook>(StubHook.Throwing(Failures.Of(type)));
            });
        RuntimeEntries.AddAll(rig.Registry);

        var listed = await rig.ListAsync(modern: false, Plain);
        var called = await rig.CallAsync(modern: true, Plain, Open, RuntimeFixture.Valid);

        Assert.Equal([RuntimeEntries.Open], listed.Names());
        Assert.Equal("Forbidden", called.Text());
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    public static TheoryData<string> Types => Failures.Types;
}
