using Neemle.ApiLite;

namespace PackConsumer.Peered;

// Consumer I (PackCheck): a REST body and an [McpTool] body shape a peer generator extends. The members of both are
// written here; the peer adds PeerAdded to each in a generated tree, after the ApiLite generators have read the type.

[AttributeUsage(AttributeTargets.Class)]
public sealed class PeerExtendsAttribute : Attribute { }

[ApiController("peer")]
public sealed class PeerRows
{
    [Post("go")]
    public Task<Outcome<int>> Go(PeerRestBody body) => throw new NotImplementedException();
}

public sealed class PeerTools
{
    [McpTenancy(McpTenancyClass.TenantFree, Reason = "the consumer has no tenants")]
    [McpTool("peer.pick")]
    public Task<Outcome<int>> Pick(PeerToolShape shape) => throw new NotImplementedException();
}

[PeerExtends]
public partial class PeerRestBody
{
    public string? Name { get; set; }
}

[PeerExtends]
public sealed partial record PeerToolShape(string Name, int? Size);
