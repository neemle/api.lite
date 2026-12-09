using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class MapSeamEraPins : LegacyEraPinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.SeamAsync(null));

    protected override Task StopHostAsync() => lease.StopAsync();
}
