using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-273 FULL 2")]
public sealed class ProtocolSecondRoundReviewTests
{
    private static string Read(string marker, string result) =>
        Controller("OrdersController",
            marker + " [Get(\"\")] public Task<Outcome<" + result
            + ">> Read() => null!;");

    [Theory(DisplayName = "[APIL-273 AC3] conflicting protobuf JSON field names are refused")]
    [InlineData("Row")]
    [InlineData("List<Row>")]
    public void Conflicting_protobuf_json_field_names_are_refused(string result)
    {
        var declarations = """
            public sealed record Row(
                [property: JsonPropertyName("order_id")] string ExternalId,
                [property: JsonPropertyName("orderId")] string InternalId);
            """ + Read("[Grpc]", result);

        var errors = Errors(declarations);

        Assert.Contains(errors, error =>
            error.StartsWith(
                "APILITE069 Shop.OrdersController.Read cannot be carried by gRPC:",
                StringComparison.Ordinal)
            && error.Contains("order_id", StringComparison.Ordinal)
            && error.Contains("orderId", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "[APIL-273 AC3] XML permits supplementary CJK characters in field names")]
    [InlineData("\U00020000code")]
    [InlineData("order\U00020000code")]
    public void Legal_supplementary_xml_field_names_are_carried(string name)
    {
        var declarations =
            "public sealed record Row("
            + "[property: JsonPropertyName(\"" + name + "\")] string Id);"
            + Read("[Soap]", "List<Row>");

        Assert.Empty(Errors(declarations));
    }

    [Theory(DisplayName = "[APIL-273 AC3] a single-letter scheme can introduce an absolute URI")]
    [InlineData("x:orders")]
    [InlineData("x:company:orders")]
    public void Absolute_namespaces_with_a_single_letter_scheme_are_carried(
        string space)
    {
        var declarations = Controller(
            "OrdersController",
            "[Soap] [Get(\"\")] public Task<Outcome<string>> Read() => null!;",
            "[SoapService(\"" + space + "\")]");

        var compilation = Compile(declarations);

        Assert.Empty(Errors(compilation));
        Assert.Equal(space, Operation(compilation, "SOAP").Owner.Namespace);
    }

    [Fact(DisplayName = "[APIL-273 AC1] one supplementary assembly character gives one package underscore")]
    public void Supplementary_assembly_character_gives_one_package_underscore()
    {
        var compilation = Compile(
            Read("[Grpc]", "string"),
            "Shop.Orders\U00020000Api");

        var operation = Operation(compilation, "gRPC");

        Assert.Equal("shop.orders_api", operation.Owner.Namespace);
    }

    [Fact(DisplayName = "[APIL-273 AC1] SOAP defaults use the normalized supplementary assembly character")]
    public void Soap_defaults_use_one_underscore_for_a_supplementary_character()
    {
        var compilation = Compile(
            Read("[Soap]", "string"),
            "Shop.Orders\U00020000Api");

        var operation = Operation(compilation, "SOAP");

        Assert.Equal("urn:shop.orders_api:Orders", operation.Owner.Namespace);
        Assert.Equal("urn:shop.orders_api:Orders/Read", operation.SoapAction);
    }
}
