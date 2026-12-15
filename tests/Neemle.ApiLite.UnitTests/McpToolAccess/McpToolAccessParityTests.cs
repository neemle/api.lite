using Xunit;
using static Neemle.ApiLite.Tests.McpSecurityFixtures;
using static Neemle.ApiLite.Tests.McpSecurityHarness;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpToolAccessParityTests
{
    private static readonly Guid User = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Resource = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static readonly string RootArguments = $$"""{"tenantId":"{{Resource}}"}""";
    private static readonly string ChildArguments = $$"""{"scopeId":"{{Resource}}"}""";

    public static TheoryData<string, string> Tools => new()
    {
        { "open.ping", "{}" },
        { "mixed.public", "{}" },
        { "mixed.auth", "{}" },
        { "mixed.perm", "{}" },
        { "mixed.current", "{}" },
        { "class.a", "{}" },
        { "derived.ping", "{}" },
        { "perm.null", "{}" },
        { "role.noauth", RootArguments },
        { "role.owner", RootArguments },
        { "role.member", RootArguments },
        { "role.either", RootArguments },
        { "role.mutate", ChildArguments },
        { "access.tenant", RootArguments },
        { "access.scope", ChildArguments },
        { "tenant.perm", RootArguments },
        { "scope.perm", ChildArguments },
        { "order.all", RootArguments },
    };

    private static void Allow()
    {
        Reset();
        Owner = User;
        Member = true;
        CanMutate = true;
        ScopeTenant = Resource;
        HoldsPermission = true;
    }

    [Theory(DisplayName = "[SEC][UC-042][APIL-174] the descriptor row agrees with the wrapper: Authorize is true "
        + "exactly when an anonymous caller is answered Unauthorized, and Permission is non-null exactly when the "
        + "authorizer is asked for an authenticated caller who passes every earlier gate")]
    [MemberData(nameof(Tools))]
    public void The_row_agrees_with_the_wrapper(string tool, string arguments)
    {
        var row = McpToolAccessProbe.Table(DeclaredPlainFixture)[tool];

        Allow();
        var anonymous = CallOn(DeclaredPlainFixture, tool, arguments, null);
        var refused = anonymous.IsError && anonymous.Text == RefusedUnauthenticated;
        Allow();
        var signedIn = CallOn(DeclaredPlainFixture, tool, arguments, User.ToString());

        Assert.Equal(row.Authorize, refused);
        Assert.False(signedIn.IsError, signedIn.Text);
        Assert.Equal(row.Permission is not null, Asked.Count > 0);
    }

    private const string RefusedUnauthenticated = "Unauthorized";
}
