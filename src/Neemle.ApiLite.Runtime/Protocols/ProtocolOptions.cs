using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Neemle.ApiLite;

// What the options of a protocol with its own wire share. These are robustness limits, not a security policy. Only this
// library derives from it (the constructor), so it is no port of a host and is not abstract.
public class ProtocolOptions
{
    // Kestrel's default request body limit, for a server that states none.
    private const long DefaultMessageBytes = 30_000_000;

    private long? maxMessageBytes;
    private int maxDepth = 64;

    private protected ProtocolOptions(string path) => Path = path;

    public bool Enabled { get; set; } = true;

    public string Path { get; set; }

    // The most bytes of one message. Unset: the server's request body limit, 30000000 when the server states none, so
    // that a protocol takes what REST takes.
    public long? MaxMessageBytes
    {
        get => maxMessageBytes;
        set => maxMessageBytes = value is null or > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "MaxMessageBytes must be over zero");
    }

    // The deepest nesting of one message, counted as REST's JSON counts it.
    public int MaxDepth
    {
        get => maxDepth;
        set => maxDepth = value > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "MaxDepth must be over zero");
    }

    // The limit of this request's message.
    internal long MessageLimit(HttpContext context) => MaxMessageBytes
        ?? context.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize
        ?? DefaultMessageBytes;
}
