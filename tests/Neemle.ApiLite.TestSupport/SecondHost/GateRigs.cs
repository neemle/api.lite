namespace Neemle.ApiLite.Tests;

internal static class GateRigs
{
    internal static IGateRig Create(string host, string surface, string form = "")
    {
        var shape = HostShape.Named(host);
        return surface switch
        {
            "rest" => new RestModelRig(GateBuilds.Rest(shape, form)),
            "mcp" => new McpModelRig(GateBuilds.Mcp(shape, form)),
            _ => throw new ArgumentException("no surface of that name: " + surface, nameof(surface)),
        };
    }

    internal static IGateRig Stripped(string host, string surface)
    {
        var shape = HostShape.Named(host);
        return surface == "rest"
            ? new RestModelRig(GateBuilds.WithoutDeclarations(shape, false))
            : new McpModelRig(GateBuilds.WithoutDeclarations(shape, true));
    }
}
