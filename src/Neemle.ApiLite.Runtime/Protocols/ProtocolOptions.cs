using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Neemle.ApiLite;

// The options a protocol of its own wire has. These are robustness limits, not a security policy.
public abstract class ProtocolOptions
{
    // Kestrel's default request body limit, for a server that states none.
    private const long DefaultMessageBytes = 30_000_000;

    private int? maxMessageBytes;
    private int maxDepth = 64;

    private protected ProtocolOptions(string path) => Path = path;

    public bool Enabled { get; set; } = true;

    public string Path { get; set; }

    // The most bytes of one message. Unset: the server's request body limit, 30000000 when the server states none, so
    // that a protocol takes what REST takes.
    public int? MaxMessageBytes
    {
        get => maxMessageBytes;
        set => maxMessageBytes = value is null or > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "MaxMessageBytes is over zero");
    }

    // The deepest nesting of one message, counted as REST's JSON counts it.
    public int MaxDepth
    {
        get => maxDepth;
        set => maxDepth = value > 0
            ? value
            : throw new ArgumentOutOfRangeException(nameof(value), value, "MaxDepth is over zero");
    }

    // The limit of this request's message.
    internal int MessageLimit(HttpContext context) => MaxMessageBytes ?? (int)Math.Min(
        context.Features.Get<IHttpMaxRequestBodySizeFeature>()?.MaxRequestBodySize ?? DefaultMessageBytes,
        int.MaxValue);
}
