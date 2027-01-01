using System.Xml;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProtocolInvalidNameTests
{
    private const string Package =
        "' has a segment that does not start with a letter, or a character other than letters, digits and '_'; name "
        + "the package on [GrpcService]";

    private static string Orders(string action, string attributes = "", string name = "OrdersController") =>
        Controller(name, action, attributes);

    private static string Action(string marker, string name = "Read") =>
        marker + " [Get(\"one\")] public Task<Outcome<string>> " + name + "() => null!;";

    [Theory(DisplayName = "[APIL-273 AC3] a gRPC package segment that does not start with a letter asks for "
        + "[GrpcService]; SOAP takes the segment as it is")]
    [InlineData("3d.Shop", "3d.shop")]
    [InlineData("Shop._internal", "shop._internal")]
    [InlineData("Shop..Orders", "shop..orders")]
    public void A_segment_without_a_letter_is_refused(string assembly, string package) => Assert.Equal(
        [Refused("Shop.OrdersController", "gRPC", "the package '" + package + Package)],
        Errors(Orders(Action("[Grpc] [Soap]")), assembly));

    [Fact(DisplayName = "[APIL-273 AC3] a package given on [GrpcService] replaces the refused one, and is held to the "
        + "same rule")]
    public void A_given_package_is_checked()
    {
        Assert.Empty(Errors(Orders(Action("[Grpc]"), "[GrpcService(\"d3.Shop_v1\")]"), "3d.Shop"));
        Assert.Equal(
            [Refused("Shop.OrdersController", "gRPC", "the package 'a-b" + Package)],
            Errors(Orders(Action("[Grpc]"), "[GrpcService(\"a-b\")]")));
    }

    [Fact(DisplayName = "[APIL-273 AC3, AC6] a Cyrillic action name is refused by gRPC and SOAP, naming the action")]
    public void A_cyrillic_action_is_refused() => Assert.Equal(
        [
            Refused("Shop.OrdersController.Читати", "SOAP",
                "'Читати' is no valid SOAP operation name; name it on [Soap]"),
            Refused("Shop.OrdersController.Читати", "gRPC",
                "'Читати' is no valid gRPC operation name; name it on [Grpc]"),
        ],
        Errors(Orders(Action("[Grpc] [Soap]", "Читати"))));

    [Fact(DisplayName = "[APIL-273 AC2, AC3] a Latin name on the marker carries a Cyrillic action")]
    public void A_given_name_replaces_the_refused_one() =>
        Assert.Empty(Errors(Orders(Action("[Grpc(\"Read\")] [Soap(\"Read\")]", "Читати"))));

    [Fact(DisplayName = "[APIL-273 AC3] a Cyrillic controller is refused once as a service of each protocol")]
    public void A_cyrillic_service_is_refused() => Assert.Equal(
        [
            Refused("Shop.Замовлення", "SOAP",
                "'Замовлення' is no valid SOAP service name; name the service on [SoapService]"),
            Refused("Shop.Замовлення", "gRPC",
                "'Замовлення' is no valid gRPC service name; name the service on [GrpcService]"),
        ],
        Errors(Orders(Action("[Grpc] [Soap]") + Action("[Grpc] [Soap]", "Find").Replace("one", "two"),
            name: "Замовлення")));

    [Fact(DisplayName = "[APIL-273 AC3] a class named Controller leaves no service name")]
    public void An_empty_service_name_is_refused() => Assert.Equal(
        [Refused("Shop.Controller", "gRPC", "'' is no valid gRPC service name; name the service on [GrpcService]")],
        Errors(Orders(Action("[Grpc]"), name: "Controller")));

    [Theory(DisplayName = "[APIL-273 AC3] a name given on a marker is held to the protocol's rule")]
    [InlineData("[Grpc(\"get-it\")]", "gRPC", "get-it", "[Grpc]")]
    [InlineData("[Grpc(\"9th\")]", "gRPC", "9th", "[Grpc]")]
    [InlineData("[Soap(\"get it\")]", "SOAP", "get it", "[Soap]")]
    public void A_given_operation_name_is_checked(string marker, string protocol, string name, string attribute) =>
        Assert.Equal(
            [Refused("Shop.OrdersController.Read", protocol,
                "'" + name + "' is no valid " + protocol + " operation name; name it on " + attribute)],
            Errors(Orders(Action(marker))));

    [Fact(DisplayName = "[APIL-273 AC3] SOAP takes an XML name gRPC refuses")]
    public void Soap_takes_a_hyphen() => Assert.Empty(Errors(Orders(Action("[Soap(\"get-it.v2\")]"))));

    [Theory(DisplayName = "[APIL-273 AC3] a SOAP namespace is an absolute URI of ASCII characters")]
    [InlineData("orders")]
    [InlineData("urn:a b")]
    [InlineData("urn:замовлення")]
    public void A_namespace_is_checked(string space) => Assert.Equal(
        [Refused("Shop.OrdersController", "SOAP",
            "the namespace '" + space + "' is no absolute URI of ASCII characters; name another one on [SoapService]")],
        Errors(Orders(Action("[Soap]"), "[SoapService(\"" + space + "\")]")));

    private static string Listed(string declarations, string type, string marker) => declarations
        + Orders(marker + " [Get(\"one\")] public Task<Outcome<List<" + type + ">>> Read() => null!;");

    [Fact(DisplayName = "[APIL-273 AC3] a Cyrillic type or member name is refused by gRPC, naming the action, and "
        + "carried by SOAP")]
    public void A_cyrillic_type_is_refused()
    {
        var declarations = "public sealed record Рядок(string Назва);";

        Assert.Equal(
            [
                Refused("Shop.OrdersController.Read", "gRPC",
                    "'Рядок', the type Shop.Рядок, is no valid gRPC name; rename it"),
                Refused("Shop.OrdersController.Read", "gRPC",
                    "'назва', the field name of a member of Shop.Рядок, is no valid gRPC name; rename it"),
            ],
            Errors(Listed(declarations, "Рядок", "[Grpc]")));
        Assert.Empty(Errors(Listed(declarations, "Рядок", "[Soap]")));
    }

    [Theory(DisplayName = "[APIL-273 AC3] a wire name given to a member is held to the protocol's rule")]
    [InlineData("user-id", "[Grpc]", "gRPC")]
    [InlineData("user id", "[Soap]", "SOAP")]
    [InlineData("1st", "[Soap]", "SOAP")]
    public void A_wire_name_is_checked(string name, string marker, string protocol) => Assert.Equal(
        [Refused("Shop.OrdersController.Read", protocol,
            "'" + name + "', the field name of a member of Shop.Row, is no valid " + protocol + " name; rename it")],
        Errors(Listed(
            "public sealed record Row([property: JsonPropertyName(\"" + name + "\")] string Id);", "Row", marker)));

    [Theory(DisplayName = "[APIL-273 AC3] a route, query or body parameter that is a field is held to the rule")]
    [InlineData("[Get(\"{ід}\")] public Task<Outcome<string>> Read(Guid ід) => null!;", "ід")]
    [InlineData("[Get(\"\")] public Task<Outcome<string>> Read(int крок) => null!;", "крок")]
    [InlineData("[Post(\"\")] public Task<Outcome<string>> Read(List<string> теги) => null!;", "теги")]
    public void A_parameter_name_is_checked(string action, string name)
    {
        Assert.Equal(
            [Refused("Shop.OrdersController.Read", "gRPC", "'" + name
                + "', the field name of a parameter of Shop.OrdersController.Read, is no valid gRPC name; rename it")],
            Errors(Orders("[Grpc] " + action)));
        Assert.Empty(Errors(Orders("[Soap] " + action)));
    }

    [Fact(DisplayName = "[APIL-273 AC3] a SOAP name is one the .NET XML reader reads, and it reads no supplementary "
        + "character in a name")]
    public void A_name_the_xml_reader_refuses_is_refused()
    {
        const string Name = "\U00020000code";
        using var reader = XmlReader.Create(new StringReader("<" + Name + "/>"));

        Assert.Throws<XmlException>(() => reader.Read());
        Assert.False(ProtocolNames.IsName(ProtocolNames.Soap, Name));
    }

    [Fact(DisplayName = "[APIL-273 AC3] an enum member gRPC cannot name is refused; SOAP writes it as a value")]
    public void An_enum_member_is_checked()
    {
        var declarations = "public enum Color { Червоний }";

        Assert.Equal(
            [Refused("Shop.OrdersController.Read", "gRPC",
                "'Color_Червоний', the value Червоний of the enum Color, is no valid gRPC name; "
                    + "rename it")],
            Errors(Listed(declarations, "Color", "[Grpc]")));
        Assert.Empty(Errors(Listed(declarations, "Color", "[Soap]")));
    }
}
