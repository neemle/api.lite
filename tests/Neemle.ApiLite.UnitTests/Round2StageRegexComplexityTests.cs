// Provenance: item APIL-60, pass FULL, round 2, exchange Q2 (proposal Q2-17).
#pragma warning disable xUnit2013, xUnit2000, xUnit1026

using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class Round2StageRegexComplexityTests(
    ITestOutputHelper output)
{
    [Fact]
    public void Unclosed_stage_candidates_are_read_linearly()
    {
        LinearityProof.IsLinear(
            output,
            4_000,
            n => string.Concat(
                Enumerable.Repeat(
                    "if (await AdmitTenancy(\n", n)),
            (text, _) =>
            {
                Assert.Empty(
                    McpAdmissionStageEmissionTests.StageLine
                        .Matches(text));
            });
    }
}
