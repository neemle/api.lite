using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolTypeNameTests
{
    private const string Account = """
        public sealed class Account
        {
            public string Name { get; set; } = "";
            public string Secret { private get; set; } = "";
        }
        """;

    private static string[] Types(string declarations, string actions, string protocol = ProtocolNames.Grpc) =>
    [
        .. Names(Compile(declarations + Controller("ShopController", actions)), protocol)
            .Where(line => line.Contains(": the type", StringComparison.Ordinal)
                || line.Contains(": the request side", StringComparison.Ordinal)
                || line.Contains(": the enum", StringComparison.Ordinal)
                || line.Contains(": the value", StringComparison.Ordinal)),
    ];

    [Fact(DisplayName = "[APIL-273 AC1] a type whose request and result sides differ is <Name>Input on the request "
        + "side and <Name> on the result side")]
    public void Two_sides_that_differ_give_two_names() => Assert.Equal(
        ["Account: the type Shop.Account", "AccountInput: the request side of the type Shop.Account"],
        Types(Account, """
            [Grpc] [Post("")] public Task<Outcome<List<Account>>> Add(List<Account> accounts) => null!;
            """));

    [Fact(DisplayName = "[APIL-273 AC1] a type that holds a differing type differs too, however deep")]
    public void A_holder_of_a_differing_type_differs()
    {
        var read = Types(Account + """
            public sealed record Holder(Account Account);
            public sealed record Outer(Holder Holder);
            """, """
            [Grpc] [Post("")] public Task<Outcome<List<Outer>>> Add(List<Outer> all) => null!;
            """);

        Assert.Equal(
            [
                "Account: the type Shop.Account",
                "AccountInput: the request side of the type Shop.Account",
                "Holder: the type Shop.Holder",
                "HolderInput: the request side of the type Shop.Holder",
                "Outer: the type Shop.Outer",
                "OuterInput: the request side of the type Shop.Outer",
            ],
            read);
    }

    [Fact(DisplayName = "[APIL-273 AC1] a type on one side only, or the same on both, keeps its name")]
    public void One_side_or_equal_sides_keep_the_name() => Assert.Equal(
        ["Account: the type Shop.Account", "Line: the type Shop.Line"],
        Types(Account + "public sealed record Line(string Sku);", """
            [Grpc] [Post("")] public Task<Outcome<List<Line>>> Add(List<Account> all) => null!;
            [Grpc] [Put("")] public Task<Outcome<string>> Change(List<Line> lines) => null!;
            """));

    [Fact(DisplayName = "[APIL-273 AC1] a non-nullable object body or result is the fields of its message, so its own "
        + "type is declared only where something refers to it")]
    public void A_flattened_type_is_not_declared() => Assert.Equal(
        ["Line: the type Shop.Line", "Node: the type Shop.Node"],
        Types("""
            public sealed record Line(string Sku);
            public sealed record Order(Line Line);
            public sealed record Node(string Name, List<Node> Children);
            """, """
            [Grpc] [Post("")] public Task<Outcome<Node>> Add(Order order) => null!;
            """));

    [Fact(DisplayName = "[APIL-273 AC1] a nullable or three-state body or result is a field holding the type")]
    public void A_nullable_object_is_declared() => Assert.Equal(
        ["Extra: the type Shop.Extra", "Line: the type Shop.Line", "Order: the type Shop.Order"],
        Types("""
            public sealed record Line(string Sku);
            public sealed record Order(Line? Line);
            public sealed record Extra(string Note);
            """, """
            [Grpc] [Post("")] public Task<Outcome<Line?>> Add(Order? order) => null!;
            [Grpc] [Put("")] public Task<Outcome<string>> Change(Optional<Extra> extra) => null!;
            """));

    private const string Colors = """
        public enum Color { Red, Green }
        [Flags] public enum Marks { One = 1, Two = 2 }
        public enum Wide : long { One = 1 }
        public enum Counted : uint { One = 1 }
        public enum Large : ulong { One = 1 }
        public sealed record Painted(
            Color[] Colors, Marks Marks, Wide Wide, Counted Counted, Large Large, Dictionary<string, Color> By);
        """;

    [Fact(DisplayName = "[APIL-273 AC1] gRPC names an enum and its values <Enum>_<Member>; a flags enum or one wider "
        + "than int32 is its integer and has no name")]
    public void Grpc_names_the_enum_and_its_values() => Assert.Equal(
        [
            "Color: the enum Shop.Color",
            "Color_Green: the value Green of the enum Color",
            "Color_Red: the value Red of the enum Color",
        ],
        Types(Colors, """
            [Grpc] [Get("")] public Task<Outcome<Painted>> Read() => null!;
            """));

    [Fact(DisplayName = "[APIL-273 AC1] SOAP names the enum type alone")]
    public void Soap_names_the_enum() => Assert.Equal(
        ["Color: the enum Shop.Color"],
        Types(Colors, """
            [Soap] [Get("")] public Task<Outcome<Painted>> Read() => null!;
            """, ProtocolNames.Soap));

    [Fact(DisplayName = "[APIL-273 AC1] the request and response names and the service are the other names of a "
        + "gRPC package; SOAP has no service among them")]
    public void The_calls_are_names_of_the_scope()
    {
        var compilation = Compile(Controller(
            "ShopController", "[Grpc] [Soap] [Get(\"\")] public Task<Outcome<string>> Read() => null!;"));

        Assert.Equal(
            [
                "Shop: the service Shop",
                "ShopReadRequest: the request of the operation Read of the service Shop",
                "ShopReadResponse: the response of the operation Read of the service Shop",
            ],
            Names(compilation, ProtocolNames.Grpc));
        Assert.Equal(
            [
                "Read: the request of the operation Read of the service Shop",
                "ReadResponse: the response of the operation Read of the service Shop",
            ],
            Names(compilation, ProtocolNames.Soap));
    }
}
