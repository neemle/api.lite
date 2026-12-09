using System.Globalization;

namespace Neemle.ApiLite;

internal enum McpEraVerdict
{
    Legacy,
    Modern,
    Refused,
}

internal readonly record struct McpEraDecision(McpEraVerdict Verdict, string? Requested)
{
    private const int DateLength = 10;
    private const string DateFormat = "yyyy-MM-dd";

    internal static McpEraDecision Decide(McpEras eras, string[] header, string? metaVersion, bool metaRead)
    {
        var fromHeader = Classify(header.Length == 1 ? header[0] : null);
        var fromMeta = Classify(metaVersion);
        if (fromHeader == Marker.Newer) return Refuse(Joined(header));
        if (fromMeta == Marker.Newer) return Refuse(metaVersion);
        var modern = fromHeader == Marker.Modern || fromMeta == Marker.Modern;
        if (modern && !eras.HasFlag(McpEras.Modern))
            return Refuse(fromHeader == Marker.Modern ? Joined(header) : metaVersion);
        if (!modern && metaRead && !eras.HasFlag(McpEras.Legacy))
            return Refuse(header.Length > 0 ? Joined(header) : metaVersion);
        return new McpEraDecision(modern ? McpEraVerdict.Modern : McpEraVerdict.Legacy, null);
    }

    internal static IReadOnlyList<string> Supported(McpEras eras) =>
        eras switch
        {
            McpEras.Both => [McpJsonRpc.ModernProtocolVersion, McpJsonRpc.ProtocolVersion],
            McpEras.Modern => [McpJsonRpc.ModernProtocolVersion],
            _ => [McpJsonRpc.ProtocolVersion],
        };

    private static string Joined(string[] header) => string.Join(',', header);

    private static McpEraDecision Refuse(string? requested) => new(McpEraVerdict.Refused, requested);

    private static Marker Classify(string? value)
    {
        if (value is null || value.Length != DateLength
            || !DateOnly.TryParseExact(value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            return Marker.None;
        var order = string.CompareOrdinal(value, McpJsonRpc.ModernProtocolVersion);
        return order == 0 ? Marker.Modern : order > 0 ? Marker.Newer : Marker.None;
    }

    private enum Marker
    {
        None,
        Modern,
        Newer,
    }
}
