using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class MapApiLiteEraPins : LegacyEraPinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.MapApiLiteAsync(null));

    protected override Task StopHostAsync() => lease.StopAsync();
}
