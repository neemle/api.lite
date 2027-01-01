using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolMemberOrderTests
{
    private const string Both = """
        [Grpc] [Soap] [Post("")] public Task<Outcome<List<Line>>> Add(List<Line> lines) => null!;
        """;

    private const string Levels = """
        public class Root
        {
            public Guid Id { get; set; }
            public virtual string Tag { get; set; } = "";
            public string Stamp { get; set; } = "";
            public string Kind() => "";
            public static string Zone => "";
            private string Note { get; set; } = "";
        }
        public class Leaf : Root
        {
            public string Sku { get; set; } = "";
            public override string Tag { get; set; } = "";
            public new int Stamp { get; set; }
            public new string Kind { get; set; } = "";
            public new string Zone { get; set; } = "";
            public string Note { get; set; } = "";
        }
        """;

    private static string[] Types(string declarations, string protocol) =>
    [
        .. Names(Compile(declarations + Controller("ShopController", Both)), protocol)
            .Where(line => line.Contains(": the type", StringComparison.Ordinal)
                || line.Contains(": the request side", StringComparison.Ordinal)),
    ];

    [Theory(DisplayName = "[APIL-273 AC1] an inherited type used both ways is one message: base and derived member "
        + "order, and rules, do not make its sides differ")]
    [InlineData("gRPC")]
    [InlineData("SOAP")]
    public void An_inherited_type_is_one_message(string protocol) => Assert.Equal(
        ["Line: the type Shop.Line"],
        Types("""
            public class Entity { public Guid Id { get; set; } public virtual string Code { get; set; } = ""; }
            public class Line : Entity
            {
                [Neemle.ApiLite.Validation.Required] public string Sku { get; set; } = "";
                public override string Code { get; set; } = "";
            }
            """, protocol));

    [Fact(DisplayName = "[APIL-273 AC3] a declared <Name>Input beside an inherited type of one message is accepted")]
    public void A_declared_input_name_is_free() => Assert.Empty(Errors("""
        public class Entity { public Guid Id { get; set; } }
        public class Line : Entity { public string Sku { get; set; } = ""; }
        public sealed record LineInput(string Note);
        """ + Controller("ShopController", Both + """

        [Grpc] [Soap] [Get("")] public Task<Outcome<List<LineInput>>> Read() => null!;
        """)));

    [Theory(DisplayName = "[APIL-273 AC1] a member on one side alone still gives two messages, inherited members "
        + "around it or not")]
    [InlineData("gRPC")]
    [InlineData("SOAP")]
    public void A_computed_member_still_differs(string protocol) => Assert.Equal(
        ["Line: the type Shop.Line", "LineInput: the request side of the type Shop.Line"],
        Types("""
            public class Entity { public Guid Id { get; set; } public string Shown => Id.ToString(); }
            public class Line : Entity { public string Sku { get; set; } = ""; }
            """, protocol));

    private static WireShape Shape() => WireShapeFixture.Read(
        WireShapeFixture.Compile(Levels, """
            [Post("")] public Task<Outcome<List<Leaf>>> Save(List<Leaf> leaves) => null!;
            """),
        "Save");

    private static string[] Placed(IEnumerable<WireShape.Message> messages) =>
        [.. Assert.Single(messages).Members.Select(member => member.Name + " " + member.Place)];

    [Fact(DisplayName = "[APIL-273 AC1] a member's place is base class first and declaration order within a class, "
        + "an override or a new member at the place of the one it replaces")]
    public void A_request_member_has_its_place() => Assert.Equal(
        ["id 0", "tag 1", "stamp 2", "sku 3", "kind 4", "zone 5", "note 6"], Placed(Shape().Requests));

    [Fact(DisplayName = "[APIL-273 AC1] a result lists its members as REST writes them and places them as the "
        + "request does")]
    public void A_result_member_has_the_same_place() => Assert.Equal(
        ["sku 3", "stamp 2", "kind 4", "zone 5", "note 6", "id 0", "tag 1"], Placed(Shape().Results));
}
