using Neemle.ApiLite;

namespace PackConsumer.Materialized;

// Consumer H (PackCheck): a REST body and an [McpTool] body shape that a peer COMPLETES with a member. The peer is an
// MSBuild target of the consumer that writes the missing members as one plain source file before the compiler (and
// before ApiLitePreCompile): the file is a compile item, so the ApiLite generators read the members as source, the
// manifest lists them and APILITE031 stays silent. The members are in Peer.Materialized.cs.txt, never in this file.

public sealed record Done(string Seen);

public static class DoneView
{
    public static string Render(Done done) => done.Seen;
}

[ApiController("materialized")]
public sealed class MaterializedRows
{
    [Post("go")]
    public Task<Outcome<Done>> Go(MaterializedRestBody body) =>
        Task.FromResult(Outcome<Done>.Ok(new Done(body.Name ?? "")));
}

public sealed class MaterializedTools
{
    [McpTenancy(McpTenancyClass.TenantFree, Reason = "the consumer has no tenants")]
    [McpTool("materialized.pick", Description = "pick one", Mask = "Nothing to pick", View = typeof(DoneView))]
    public Task<Outcome<Done>> Pick(MaterializedToolShape shape) =>
        Task.FromResult(Outcome<Done>.Ok(new Done(shape.Name)));
}

[McpToolHost]
public partial class MaterializedMcp : McpHost;

public sealed partial class MaterializedRestBody
{
    public string? Name { get; set; }
}

public sealed partial class MaterializedToolShape
{
    public MaterializedToolShape(string name) => Name = name;

    public string Name { get; }
}
