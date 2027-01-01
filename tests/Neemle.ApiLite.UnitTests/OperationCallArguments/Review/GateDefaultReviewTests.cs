using System;
using System.Linq;
using Neemle.ApiLite.Generator;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
[Trait("Review", "APIL-240 FULL 1")]
public sealed class GateDefaultReviewTests
{
    [Fact]
    public void Different_defaults_for_a_gate_only_tenant_are_rejected()
    {
        var source = ArgumentHost.Source
            .Replace(
                "[Get(\"t/{tenantId}\")]",
                "[Get(\"first/{tenantId=22222222-2222-2222-2222-222222222222}\")] "
                + "[Put(\"second/{tenantId=33333333-3333-3333-3333-333333333333}\")]",
                StringComparison.Ordinal)
            .Replace(
                "Tenanted(Guid tenantId, int size) => Seen.Ran(tenantId, size)",
                "Tenanted(int size) => Seen.Ran(size)",
                StringComparison.Ordinal);

        var run = OperationCallFixture.Generate(
            source, BuildProperties.None, new ProtocolGenerator(),
            new JsonCodecGenerator(), new ApiGenerator());

        Assert.Contains(run.Diagnostics, d =>
            d.Id == "APILITE069"
            && d.GetMessage().Contains("Tenanted", StringComparison.Ordinal)
            && d.GetMessage().Contains("differently", StringComparison.Ordinal));
        Assert.DoesNotContain(OperationCallFixture.Files(run),
            name => name.StartsWith("GuardedController_Tenanted_", StringComparison.Ordinal));
    }
}
