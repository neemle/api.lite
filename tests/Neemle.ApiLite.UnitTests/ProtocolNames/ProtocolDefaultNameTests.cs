using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolDefaultNameTests
{
    private static readonly string Both = Controller(
        "OrdersController", "[Grpc] [Soap] [Get(\"one\")] public Task<Outcome<string>> Read() => null!;");

    [Fact(DisplayName = "[APIL-273 AC1] a gRPC method defaults to the assembly's package, the controller without "
        + "Controller, the action name and <Service><Method>Request and Response")]
    public void A_grpc_method_has_the_default_names()
    {
        var read = Operation(Compile(Both), ProtocolNames.Grpc);

        Assert.Equal("shop.orders", read.Owner.Namespace);
        Assert.Equal("Orders", read.Owner.Name);
        Assert.Equal("Shop.OrdersController", read.Owner.Type);
        Assert.Equal("Read", read.Name);
        Assert.Equal("OrdersReadRequest", read.Request);
        Assert.Equal("OrdersReadResponse", read.Response);
        Assert.Equal("shop.orders", read.Scope);
    }

    [Fact(DisplayName = "[APIL-273 AC1] a SOAP operation defaults to urn:<package>:<Service>, soapAction "
        + "<namespace>/<Operation> and the elements <Operation> and <Operation>Response")]
    public void A_soap_operation_has_the_default_names()
    {
        var read = Operation(Compile(Both), ProtocolNames.Soap);

        Assert.Equal("urn:shop.orders:Orders", read.Owner.Namespace);
        Assert.Equal("urn:shop.orders:Orders/Read", read.SoapAction);
        Assert.Equal("Read", read.Request);
        Assert.Equal("ReadResponse", read.Response);
        Assert.Equal("Shop.OrdersController", read.Scope);
    }

    [Theory(DisplayName = "[APIL-273 AC1] the package is the assembly name in lower case, each character outside "
        + "a-z 0-9 _ . written _")]
    [InlineData("Shop.Orders", "shop.orders")]
    [InlineData("Shop-Orders.9_z", "shop_orders.9_z")]
    [InlineData("a:` {é0", "a_____0")]
    public void The_package_keeps_the_proto_characters(string assembly, string package) =>
        Assert.Equal(package, ProtocolNames.Package(assembly));

    [Theory(DisplayName = "[APIL-273 AC1] a service is the controller class name without a Controller suffix")]
    [InlineData("OrdersController", "Orders")]
    [InlineData("Orders", "Orders")]
    [InlineData("ControllerRoom", "ControllerRoom")]
    public void The_service_drops_the_suffix(string controller, string service) =>
        Assert.Equal(service, ProtocolNames.Service(controller));

    [Theory(DisplayName = "[APIL-273 AC1] a holder or wrapper is the field name cased as protoc names a map's entry "
        + "message, and the suffix")]
    [InlineData("tags", ProtocolNames.ListHolder, "TagsList")]
    [InlineData("by_key_id", ProtocolNames.MapHolder, "ByKeyIdMap")]
    [InlineData("_a__b_", ProtocolNames.ItemHolder, "ABItem")]
    [InlineData("unitPrice", ProtocolNames.ValueWrapper, "UnitPriceValue")]
    public void A_holder_is_named_after_its_field(string field, string suffix, string name) =>
        Assert.Equal(name, ProtocolNames.Nested(field, suffix));

    [Theory(DisplayName = "[APIL-273 AC3] the protobuf JSON name of a field drops each _ and raises the next letter")]
    [InlineData("order_id", "orderId")]
    [InlineData("orderId", "orderId")]
    [InlineData("_id", "Id")]
    [InlineData("a__b_", "aB")]
    public void A_field_has_a_protobuf_json_name(string field, string name) =>
        Assert.Equal(name, ProtocolNames.JsonName(field));

    [Fact(DisplayName = "[APIL-273 AC1] an enum value is <Enum>_<Member> and a holder's own field is value or values")]
    public void The_value_and_inner_field_names()
    {
        Assert.Equal("Color_Red", ProtocolNames.EnumValue("Color", "Red"));
        Assert.Equal("values", ProtocolNames.HeldCollection);
        Assert.Equal("value", ProtocolNames.HeldValue);
    }

    [Fact(DisplayName = "[APIL-273 AC1] route and query parameters are fields of the request; the caller and the "
        + "token are not")]
    public void The_sent_parameters_are_fields()
    {
        var read = Operation(Compile(Controller("OrdersController", """
            [Grpc] [Get("{id}")]
            public Task<Outcome<string>> Read(Guid id, int page, [CurrentUser] Guid user, CancellationToken ct) =>
                null!;
            """)), ProtocolNames.Grpc);

        Assert.Equal(["id", "page"], read.Action.Sent.AsEnumerable());
        Assert.Empty(read.Action.Refusals);
    }

    [Fact(DisplayName = "[APIL-273] a partial method is read once, whichever part carries the marker and the verb")]
    public void A_partial_method_is_one_operation()
    {
        var read = Operations(Compile("""
            [ApiController("orders")]
            public sealed partial class OrdersController
            {
                [Get("one")] public partial Task<Outcome<string>> Read();
                [Grpc] public partial Task<Outcome<string>> Read() => null!;
            }
            """));

        Assert.Equal("Shop.OrdersController.Read()", Assert.Single(read).Action.Signature);
    }

    [Theory(DisplayName = "[APIL-273] a marked method REST maps no action of has no names: APIL-236 refuses it")]
    [InlineData("[ApiController(\"o\")] public sealed class C { [Grpc] public Task Read() => null!; }")]
    [InlineData("public sealed class C { [Grpc] [Get(\"x\")] public Task Read() => null!; }")]
    [InlineData("[ApiController(\"o\")] public sealed record C { [Grpc] [Get(\"x\")] public Task Read() => null!; }")]
    public void A_refused_marker_has_no_names(string declarations) =>
        Assert.Empty(Operations(Compile(declarations)));

    [Fact(DisplayName = "[APIL-273] under ApiLiteJson=stj a marked action has no names: APIL-236 refuses it")]
    public void Under_stj_there_are_no_names()
    {
        var driver = Driver(Compile(Both), ProtocolFixture.Json("stj"));

        Assert.All(PipelineFixture.Read(driver, ProtocolGenerator.NamesStep), output => Assert.Null(output.Value));
        Assert.Equal(2, driver.GetRunResult().Diagnostics.Length);
    }
}
