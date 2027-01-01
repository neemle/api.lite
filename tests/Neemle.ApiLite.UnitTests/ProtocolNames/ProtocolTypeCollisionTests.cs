using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolTypeCollisionTests
{
    private const string Read = """
        [Grpc] [Get("")] public Task<Outcome<Holder>> Read() => null!;
        """;

    [Fact(DisplayName = "[APIL-273 AC3] two closings of one generic type are refused with a way out that names no "
        + "marker, since none names a type")]
    public void Two_closings_name_no_marker()
    {
        var errors = Errors("""
            public sealed record User(string Name);
            public sealed record Box<T>(T Item);
            public sealed record Holder(Box<User> One, Box<User?> Other);
            """ + Controller("ShopController", Read));

        Assert.Equal(
            [Refused("Shop.ShopController.Read", "gRPC",
                "the name 'Box' is given to the type Shop.Box<Shop.User> and to the type Shop.Box<Shop.User?>; no "
                + "marker names a type, so rename one, or declare a type of its own where one is a closing of a "
                + "generic type")],
            errors);
    }

    [Fact(DisplayName = "[APIL-273 AC3] a declared type of its own in place of one closing is that way out")]
    public void A_type_of_its_own_is_accepted() => Assert.Empty(Errors("""
        public sealed record User(string Name);
        public sealed record Box<T>(T Item);
        public sealed record MaybeUser(User? Item);
        public sealed record Holder(Box<User> One, MaybeUser Other);
        """ + Controller("ShopController", Read)));
}
