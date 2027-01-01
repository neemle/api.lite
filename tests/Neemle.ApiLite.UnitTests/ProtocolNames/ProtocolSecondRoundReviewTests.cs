using System;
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
}
