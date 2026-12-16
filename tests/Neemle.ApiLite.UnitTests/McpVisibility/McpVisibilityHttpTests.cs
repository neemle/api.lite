using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpVisibilityHttpTests
{
    private static Action<IServiceCollection> Authenticated(IAuthorizer authorizer) => services => services
        .AddSingleton<IAuthenticator, SecHeaderAuthenticator>()
        .AddSingleton(authorizer);

    public static TheoryData<bool, string, string[]> Cases => new()
    {
        { false, Plain, [Open, Signed] },
        { false, Granted, [Open, Signed, Guarded] },
        { true, Plain, [Open, Signed] },
        { true, Granted, [Open, Signed, Guarded] },
    };

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC1 AC10] over HTTP, as MapApiLite serves it, a user without the "
                          + "permission sees 2 tools and an authorized one 3, on the legacy and the modern list")]
    [MemberData(nameof(Cases))]
    public async Task A_user_sees_what_it_may_call(bool modern, string user, string[] expected)
    {
        await using var rig = await VisibilityRig.StartAsync(
            StandardRegistration(), services: Authenticated(new VisibilityCallers.Granting()));

        var reply = modern ? await rig.ModernAsync("tools/list", user) : await rig.LegacyAsync("tools/list", user);

        Assert.Equal(200, reply.Status);
        Assert.Equal(
            expected.Order(StringComparer.Ordinal),
            VisibilityCallers.NamesOf(reply.Body).Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC1 AC10] over HTTP on a host with no authenticator an anonymous "
                          + "caller sees the one Public tool on both lists")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_anonymous_caller_sees_the_public_tool(bool modern)
    {
        await using var rig = await VisibilityRig.StartAsync(
            StandardRegistration(),
            services: services => services.AddSingleton<IAuthorizer, VisibilityCallers.Granting>());

        var reply = modern ? await rig.ModernAsync("tools/list", null) : await rig.LegacyAsync("tools/list", null);

        Assert.Equal(200, reply.Status);
        Assert.Equal([Open], VisibilityCallers.NamesOf(reply.Body));
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-104 AC3 AC10] over HTTP an authorizer that throws leaves the "
                          + "permissioned tool out, the list answers 200 and the exception text is not on the wire")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_throwing_authorizer_still_answers_the_list(bool modern)
    {
        await using var rig = await VisibilityRig.StartAsync(
            StandardRegistration(), services: Authenticated(new VisibilityCallers.Throwing()));

        var reply = modern
            ? await rig.ModernAsync("tools/list", Granted)
            : await rig.LegacyAsync("tools/list", Granted);

        Assert.Equal(200, reply.Status);
        Assert.Equal([Open, Signed], VisibilityCallers.NamesOf(reply.Body).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(VisibilityCallers.Throwing.Secret, reply.Body, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-042][APIL-104 AC5 AC10] a protected runtime tool added to the registry is not on "
                        + "the list of a user, and a protected generated tool leaves no output schema either")]
    public async Task A_protected_runtime_tool_is_not_listed()
    {
        await using var rig = await VisibilityRig.StartAsync(
            StandardRegistration(), services: Authenticated(new VisibilityCallers.Granting()));
        rig.Registry.Add(McpGateRig.Entry("rt.secret", McpToolAccess.Permission(Needed)));

        var reply = await rig.ModernAsync("tools/list", Plain);

        Assert.DoesNotContain("rt.secret", reply.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("schema-of-" + Guarded, reply.Body, StringComparison.Ordinal);
    }
}
