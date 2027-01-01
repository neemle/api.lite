using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-273 FULL 5")]
public sealed class ProtocolFifthRoundReviewTests
{
    [Fact(DisplayName = "[APIL-273 AC3] a service sharing the name of two generic closings does not hide "
        + "the remedy for the collision between those closings")]
    public void A_service_does_not_hide_the_remedy_for_two_closings()
    {
        var errors = Errors("""
            public sealed record User(string Name);
            public sealed record Box<T>(T Item);
            public sealed record Holder(Box<User> One, Box<User?> Other);
            """ + Controller("BoxController", """
            [Grpc] [Get("")] public Task<Outcome<Holder>> Read() => null!;
            """));

        Assert.Contains(errors, error =>
            error.Contains("the name 'Box'", StringComparison.Ordinal)
            && error.Contains("the type Shop.Box<Shop.User>", StringComparison.Ordinal)
            && error.Contains("the type Shop.Box<Shop.User?>", StringComparison.Ordinal)
            && error.Contains("declare a type of its own", StringComparison.Ordinal));
    }
}
