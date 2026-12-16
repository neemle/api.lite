using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpHiddenToolCallTests
{
    private const string Forbidden = "Forbidden";

    private const string Unauthorized = "Unauthorized";

    private static Action<IServiceCollection> Services(bool authenticated) => services =>
    {
        RuntimeFixture.Declared(services);
        services.AddSingleton<IAuthorizer, VisibilityCallers.Granting>();
        if (authenticated) services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>();
    };

    private static async Task<RuntimeRig> StartAsync(bool authenticated)
    {
        McpSecurityFixtures.Reset();
        var rig = await RuntimeRig.StartAsync(RuntimeFixture.Registration, Services(authenticated));
        RuntimeEntries.AddAll(rig.Registry);
        return rig;
    }

    public static TheoryData<bool, string, string> Hidden => new()
    {
        { false, Guarded, RuntimeFixture.Valid },
        { false, Guarded, RuntimeFixture.Malformed },
        { false, RuntimeEntries.Guarded, RuntimeFixture.Valid },
        { false, RuntimeEntries.Guarded, RuntimeFixture.Malformed },
        { true, Guarded, RuntimeFixture.Valid },
        { true, Guarded, RuntimeFixture.Malformed },
        { true, RuntimeEntries.Guarded, RuntimeFixture.Valid },
        { true, RuntimeEntries.Guarded, RuntimeFixture.Malformed },
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3] over HTTP, both eras, a signed-in caller without the permission "
                          + "who calls a tool the list does not show (generated or registry) is refused 'Forbidden' "
                          + "whatever the arguments are, and the action and the handler never run")]
    [MemberData(nameof(Hidden))]
    public async Task An_unlisted_tool_answers_the_refusal(bool modern, string tool, string arguments)
    {
        await using var rig = await StartAsync(authenticated: true);

        var reply = await rig.CallAsync(modern, Plain, tool, arguments);

        Assert.Equal(200, reply.Status);
        Assert.True(reply.IsToolError(), reply.Body);
        Assert.Equal(Forbidden, reply.Text());
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3] the refusal of an unlisted tool is the same bytes whether the "
                          + "arguments are valid or malformed, so a caller who may not see the tool learns nothing "
                          + "of its declared arguments")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_refusal_does_not_depend_on_the_arguments(bool modern)
    {
        await using var rig = await StartAsync(authenticated: true);

        foreach (var tool in new[] { Guarded, RuntimeEntries.Guarded })
        {
            var valid = await rig.CallAsync(modern, Plain, tool, RuntimeFixture.Valid);
            var malformed = await rig.CallAsync(modern, Plain, tool, RuntimeFixture.Malformed);
            var wrongType = await rig.CallAsync(modern, Plain, tool, """{"text":42}""");

            Assert.Equal(valid.Body, malformed.Body);
            Assert.Equal(valid.Body, wrongType.Body);
        }
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3] a caller who may see the tool still gets the argument "
                          + "validation answer for malformed arguments, and runs the tool with valid ones")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_permitted_caller_is_validated_and_runs(bool modern)
    {
        await using var rig = await StartAsync(authenticated: true);

        foreach (var tool in new[] { Guarded, RuntimeEntries.Guarded })
        {
            var ran = McpSecurityFixtures.Ran;
            var malformed = await rig.CallAsync(modern, Granted, tool, RuntimeFixture.Malformed);
            Assert.NotEqual(Forbidden, malformed.Text());
            Assert.Equal(ran, McpSecurityFixtures.Ran);
            Assert.False((await rig.CallAsync(modern, Granted, tool, RuntimeFixture.Valid)).IsToolError());
        }

        Assert.Equal(2, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3] over HTTP on a host with no authenticator an anonymous caller "
                          + "who calls a protected tool is refused 'Unauthorized' whatever the arguments are, and "
                          + "nothing runs")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_anonymous_caller_is_refused_unauthorized(bool modern)
    {
        await using var rig = await StartAsync(authenticated: false);

        foreach (var tool in new[] { Signed, Guarded, RuntimeEntries.Signed, RuntimeEntries.Guarded })
        foreach (var arguments in new[] { RuntimeFixture.Valid, RuntimeFixture.Malformed })
        {
            var reply = await rig.CallAsync(modern, null, tool, arguments);

            Assert.Equal(Unauthorized, reply.Text());
            Assert.True(reply.IsToolError());
        }

        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-164 AC3] a tool that is listed but whose host gate refuses the call is "
                          + "refused 'Forbidden' and its handler never runs, both eras")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_listed_tool_the_gate_refuses_is_refused(bool modern)
    {
        await using var rig = await StartAsync(authenticated: true);
        rig.Registry.Add(RuntimeEntries.With("rt.denied", McpToolAccess.Public, _ => Task.FromResult(false)));

        var listed = (await rig.ListAsync(modern, Plain)).Names();
        var reply = await rig.CallAsync(modern, Plain, "rt.denied", RuntimeFixture.Valid);

        Assert.Contains("rt.denied", listed);
        Assert.Equal(Forbidden, reply.Text());
        Assert.Equal(0, McpSecurityFixtures.Ran);
    }

    [Theory(DisplayName = "[UC-041][APIL-164 AC3] an unknown name still answers 'Unknown tool' in its era "
                          + "(-32601 legacy, -32602 modern); the difference from a protected name that a caller who "
                          + "may not see it gets the refusal is the accepted contract of AC3")]
    [InlineData(false, -32601)]
    [InlineData(true, -32602)]
    public async Task An_unknown_name_is_unknown(bool modern, int code)
    {
        await using var rig = await StartAsync(authenticated: true);

        var unknown = await rig.CallAsync(modern, Plain, "no.such.tool");
        var hidden = await rig.CallAsync(modern, Plain, Guarded, RuntimeFixture.Valid);

        Assert.Equal(code, unknown.ErrorCode());
        Assert.Null(hidden.ErrorCode());
        Assert.NotEqual(unknown.Text(), hidden.Text());
    }
}
