using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-273 FULL 1")]
public sealed class ProtocolAttackReviewTests
{
    private static string Read(string marker, string result) =>
        Controller("OrdersController",
            marker + " [Get(\"\")] public Task<Outcome<" + result
            + ">> Read() => null!;");

    [Theory(DisplayName = "[APIL-273 AC1] a non-flattened response has a result field")]
    [InlineData("[Grpc]", "gRPC", "string")]
    [InlineData("[Grpc]", "gRPC", "int")]
    [InlineData("[Grpc]", "gRPC", "List<string>")]
    [InlineData("[Grpc]", "gRPC", "Row?")]
    [InlineData("[Soap]", "SOAP", "string")]
    [InlineData("[Soap]", "SOAP", "int")]
    [InlineData("[Soap]", "SOAP", "List<string>")]
    [InlineData("[Soap]", "SOAP", "Row?")]
    public void Non_flattened_responses_keep_the_result_field(
        string marker, string protocol, string result)
    {
        var compilation = Compile(
            "public sealed record Row(string Id);"
            + Read(marker, result));

        var operation = Operation(compilation, protocol);
        var contents = ProtocolContents.Of(operation);

        Assert.Contains(contents.Fields, field => field.Name == "result");
    }

    [Theory(DisplayName = "[APIL-273 AC3] malformed absolute SOAP namespaces are refused")]
    [InlineData("https://example.com/orders/%ZZ")]
    [InlineData("https://example.com/orders/%")]
    [InlineData("https://[::1/orders")]
    [InlineData("https://example.com/<orders>")]
    public void Malformed_absolute_namespaces_are_refused(string space)
    {
        var declarations = Controller(
            "OrdersController",
            "[Soap] [Get(\"\")] public Task<Outcome<string>> Read() => null!;",
            "[SoapService(\"" + space + "\")]");

        Assert.Equal(
            [
                Refused("Shop.OrdersController", "SOAP",
                    "the namespace '" + space
                    + "' is no absolute URI of ASCII characters; "
                    + "name another one on [SoapService]"),
            ],
            Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC3] XML permits a middle dot inside a field name")]
    public void Legal_xml_middle_dot_is_carried()
    {
        var declarations =
            "public sealed record Row("
            + "[property: JsonPropertyName(\"order\u00B7id\")] string Id);"
            + Read("[Soap]", "List<Row>");

        Assert.Empty(Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC3] a Unicode letter outside XML NameStartChar is refused")]
    public void Illegal_xml_start_character_is_refused()
    {
        const string Name = "\u00AAcode";
        var declarations =
            "public sealed record Row("
            + "[property: JsonPropertyName(\"" + Name + "\")] string Id);"
            + Read("[Soap]", "List<Row>");

        Assert.Equal(
            [
                Refused("Shop.OrdersController.Read", "SOAP",
                    "'" + Name + "', the field name of a member of Shop.Row,"
                    + " is no valid SOAP name; rename it"),
            ],
            Errors(declarations));
    }

    [Fact(DisplayName = "[APIL-273 AC3, AC5] each refused overload reports at its own marker")]
    public void Refused_overloads_keep_both_diagnostic_locations()
    {
        var compilation = Compile(Controller("OrdersController", """
            [Grpc("ReadById")]
            [Get("{id}")]
            public Task<Outcome<string>> Read(
                Guid id, HttpContext context) => null!;

            [Grpc("ReadByPage")]
            [Get("")]
            public Task<Outcome<string>> Read(
                int page, HttpContext context) => null!;
            """));

        var diagnostics = Driver(compilation)
            .GetRunResult()
            .Diagnostics
            .Where(d => d.Id == "APILITE069"
                && d.GetMessage().Contains(
                    "HttpContext parameter 'context'",
                    StringComparison.Ordinal))
            .ToArray();

        var locations = diagnostics
            .Select(d => d.Location.GetLineSpan().StartLinePosition.Line)
            .Distinct()
            .Order()
            .ToArray();

        Assert.Collection(
            locations,
            first => Assert.True(first >= 0),
            second => Assert.True(second >= 0));
    }
}
