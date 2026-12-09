using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class LegacyErasMapApiLiteEraPins : LegacyEraPinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.MapApiLiteAsync(McpEras.Legacy));

    protected override Task StopHostAsync() => lease.StopAsync();
}

[Trait("Layer", "Unit")]
public sealed class LegacyErasMapSeamEraPins : LegacyEraPinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.SeamAsync(McpEras.Legacy));

    protected override Task StopHostAsync() => lease.StopAsync();
}

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class LegacyErasMapApiLiteWirePins : LegacyWirePinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.MapApiLiteAsync(McpEras.Legacy));

    protected override Task StopHostAsync() => lease.StopAsync();
}

[Trait("Layer", "Unit")]
public sealed class LegacyErasMapSeamWirePins : LegacyWirePinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.SeamAsync(McpEras.Legacy));

    protected override Task StopHostAsync() => lease.StopAsync();
}

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class BothErasMapApiLiteEraPins : LegacyEraPinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.MapApiLiteAsync(McpEras.Both));

    protected override Task StopHostAsync() => lease.StopAsync();
}

[Trait("Layer", "Unit")]
public sealed class BothErasMapSeamEraPins : LegacyEraPinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.SeamAsync(McpEras.Both));

    protected override Task StopHostAsync() => lease.StopAsync();
}

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class BothErasMapApiLiteWirePins : LegacyWirePinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.MapApiLiteAsync(McpEras.Both));

    protected override Task StopHostAsync() => lease.StopAsync();
}

[Trait("Layer", "Unit")]
public sealed class BothErasMapSeamWirePins : LegacyWirePinsBase
{
    private readonly EraPinHostLease lease = new();

    protected override Task<Uri> StartHostAsync() => lease.StartAsync(EraPinHosts.SeamAsync(McpEras.Both));

    protected override Task StopHostAsync() => lease.StopAsync();
}
