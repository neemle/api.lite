using System;
using Xunit;
using static Neemle.ApiLite.Tests.NamesFixture;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-273 FULL 3")]
public sealed class ProtocolThirdRoundReviewTests
{
    [Theory(DisplayName = "[APIL-273 AC3] conflicting protobuf enum value names are refused")]
    [InlineData("PowerUnit", "mW", "MW")]
    [InlineData("TransferRateUnit", "Mbps", "MBps")]
    public void Conflicting_protobuf_enum_value_names_are_refused(
        string enumeration, string first, string second)
    {
        var declarations = $$"""
            public enum {{enumeration}}
            {
                Unspecified = 0,
                {{first}} = 1,
                {{second}} = 2
            }

            public sealed record Reading(double Amount, {{enumeration}} Unit);
            """ + Controller(
                "TelemetryController",
                "[Grpc] [Get(\"\")] public Task<Outcome<Reading>> Read() => null!;");

        var errors = Errors(declarations);

        Assert.Contains(errors, error =>
            error.StartsWith(
                "APILITE069 Shop.TelemetryController.Read cannot be carried by gRPC:",
                StringComparison.Ordinal)
            && error.Contains(enumeration, StringComparison.Ordinal)
            && error.Contains(first, StringComparison.Ordinal)
            && error.Contains(second, StringComparison.Ordinal));
    }
}
