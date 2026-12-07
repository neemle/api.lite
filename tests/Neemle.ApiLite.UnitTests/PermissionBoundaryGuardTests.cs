using Xunit;

namespace Neemle.ApiLite.Tests;

// APIL-60 FULL round 1, exchange P4, finding D1: the permission half of the compound gate is found in the generated
// text only when the expression ends where the emitted one does. The text a reviewer modified by chaining a call onto
// the awaited permission check is the same expression with something else on its end, and must not be counted.
[Trait("Layer", "Unit")]
public sealed class PermissionBoundaryGuardTests
{
    private const string PermissionHalf =
        "!await __tenantAccess.HasPermission(global::System.Guid.Parse(__uid), __tenantId, "
        + "\"fixture.compound.manage\")";

    [Fact(DisplayName = "the check of the compound gate refuses a permission call that has another call chained on it")]
    public void The_check_refuses_a_chained_permission_result()
    {
        const string mutated =
            "if (await __tenantAccess.TenantOwner(__tenantId) != global::System.Guid.Parse(__uid) &&\n"
            + "    !await __tenantAccess.HasPermission(global::System.Guid.Parse(__uid), __tenantId, "
            + "\"fixture.compound.manage\").ContinueWith(_ => true))\n{\n    return;\n}";

        Assert.Equal(0, GeneratedText.CountBefore(mutated, PermissionHalf, ")", "||", "&&"));
    }

    [Theory(DisplayName = "the check of the compound gate counts the permission half that ends where the gate does")]
    [InlineData(")")]
    [InlineData(" )")]
    [InlineData("\n    )")]
    [InlineData(" || x)")]
    [InlineData(" && x)")]
    public void The_check_counts_the_emitted_ending(string tail)
    {
        var text = "if (a != b && " + PermissionHalf + tail;

        Assert.Equal(1, GeneratedText.CountBefore(text, PermissionHalf, ")", "||", "&&"));
    }

    [Fact(DisplayName = "the check of the compound gate counts nothing at the end of the text")]
    public void The_check_counts_nothing_when_nothing_follows()
    {
        Assert.Equal(0, GeneratedText.CountBefore(PermissionHalf, PermissionHalf, ")", "||", "&&"));
    }
}
