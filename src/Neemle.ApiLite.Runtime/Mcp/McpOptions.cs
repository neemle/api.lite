namespace Neemle.ApiLite;

public sealed class McpOptions
{
    private McpEras eras = McpEras.Legacy;

    // The origins, besides the server's own, that a browser may call the MCP endpoint from, written as scheme://host[:port]
    // (an absent port is the default of the scheme; the scheme and the host are compared without regard to case) or as
    // the literal null. A request that carries no Origin header, or one equal to the request's own origin, needs no entry.
    public IList<string> AllowedOrigins { get; } = [];

    public McpEras Eras
    {
        get => eras;
        set => eras = Enum.IsDefined(value)
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "Eras is Legacy, Modern or Both");
    }
}
