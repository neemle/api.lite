// APIL-191 (T6b) AC2, on the interface alone: the result matrix of the two default members. TRANSITIONAL: APIL-184
// removes both members and deletes these rows.
using Xunit;
using static Neemle.ApiLite.Tests.SeamAuthorizers;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AuthorizerSeamTests
{
    private static readonly Guid Tenant = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Theory(DisplayName = "[APIL-191] the three-argument call reaches an implementation of the two-argument member only, "
                          + "with the user and the permission in that order and no tenant, and returns its answer")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_two_argument_implementation_is_reached_through_the_three_argument_call(bool granted)
    {
        var authorizer = new TwoOnly(granted);

        var answer = await ((IAuthorizer)authorizer).HasPermissionAsync(User, Permission, Tenant);

        Assert.Equal(granted, answer);
        Assert.Equal([(User, Permission)], authorizer.Calls);
    }

    [Theory(DisplayName = "[APIL-191] the same through an explicit implementation of the two-argument member")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_explicit_two_argument_implementation_is_reached(bool granted)
    {
        var authorizer = new TwoOnlyExplicit(granted);

        var answer = await ((IAuthorizer)authorizer).HasPermissionAsync(User, Permission, null);

        Assert.Equal(granted, answer);
        Assert.Equal([(User, Permission)], authorizer.Calls);
    }

    [Theory(DisplayName = "[APIL-191] an implementation of the three-argument member only is called exactly as before, "
                          + "with the tenant")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_three_argument_implementation_is_unchanged(bool granted)
    {
        var authorizer = new ThreeOnly(granted);

        var answer = await ((IAuthorizer)authorizer).HasPermissionAsync(User, Permission, Tenant);

        Assert.Equal(granted, answer);
        Assert.Equal([(User, Permission, (Guid?)Tenant)], authorizer.Calls);
    }

    [Theory(DisplayName = "[APIL-191] an implementation of both is asked the three-argument member, never the "
                          + "two-argument one")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_three_argument_member_wins_when_both_exist(bool threeAnswer)
    {
        var authorizer = new Both(threeAnswer);

        var answer = await ((IAuthorizer)authorizer).HasPermissionAsync(User, Permission, Tenant);

        Assert.Equal(threeAnswer, answer);
        Assert.Empty(authorizer.TwoCalls);
        Assert.Equal([(User, Permission, (Guid?)Tenant)], authorizer.ThreeCalls);
    }

    [Fact(DisplayName = "[APIL-191] an implementation of neither fails the three-argument call with "
                        + "NotSupportedException naming Neemle.ApiLite.IAuthorizer")]
    public async Task Neither_member_fails_the_three_argument_call_loudly()
    {
        IAuthorizer authorizer = new Neither();

        var thrown = await Assert.ThrowsAsync<NotSupportedException>(
            () => authorizer.HasPermissionAsync(User, Permission, Tenant));

        Assert.Contains("Neemle.ApiLite.IAuthorizer", thrown.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-191] an implementation of neither fails the two-argument call the same way")]
    public async Task Neither_member_fails_the_two_argument_call_loudly()
    {
        IAuthorizer authorizer = new Neither();

        var thrown = await Assert.ThrowsAsync<NotSupportedException>(
            () => authorizer.HasPermissionAsync(User, Permission));

        Assert.Contains("Neemle.ApiLite.IAuthorizer", thrown.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[APIL-191] the two-argument call of a three-argument-only implementation fails and does not "
                        + "recurse into the three-argument member")]
    public async Task The_two_argument_default_does_not_call_back()
    {
        var authorizer = new ThreeOnly(granted: true);

        await Assert.ThrowsAsync<NotSupportedException>(
            () => ((IAuthorizer)authorizer).HasPermissionAsync(User, Permission));

        Assert.Empty(authorizer.Calls);
    }
}
