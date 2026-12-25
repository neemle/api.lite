namespace Neemle.ApiLite;

internal static class McpEventDeliveries
{
    internal const McpEventDelivery All = McpEventDelivery.Poll | McpEventDelivery.Push | McpEventDelivery.Webhook;

    internal static bool Known(McpEventDelivery modes) => (modes & ~All) == 0;

    internal static bool Valid(McpEventDelivery modes) => modes != 0 && Known(modes);

    internal static IEnumerable<string> Names(McpEventDelivery modes)
    {
        if (modes.HasFlag(McpEventDelivery.Poll)) yield return "poll";
        if (modes.HasFlag(McpEventDelivery.Push)) yield return "push";
        if (modes.HasFlag(McpEventDelivery.Webhook)) yield return "webhook";
    }
}
