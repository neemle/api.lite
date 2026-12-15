using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class OriginIdSourceTests
{
    [Fact(DisplayName = "[SEC][UC-044] [APIL-100] the default origin id is a runtime UUID, which needs no "
                        + "cryptography library: every one carries the version 4 and variant bits")]
    public void The_default_id_is_a_runtime_uuid()
    {
        using var registered = new DistributionInstance();
        var ids = Enumerable.Range(0, 32)
            .Select(_ => new InMemoryMcpChangeSignal().InstanceId)
            .Append(registered.Signal.InstanceId);

        Assert.All(ids, id => Assert.Equal((4, 2), (id.Version, id.Variant >> 2)));
    }
}
