using System.Text.Json;

namespace Neemle.ApiLite.Tests;

internal static class BrokenBatches
{
    internal static McpEventBatch Of(string shape) => shape switch
    {
        "no batch" => null!,
        "no events" => new McpEventBatch(null!, "c", false, false),
        "no cursor" => new McpEventBatch([], null!, false, false),
        _ => new McpEventBatch([Occurrence(shape, "c")], "c", false, false),
    };

    internal static McpEventOccurrence Occurrence(string shape, string cursor) => shape switch
    {
        "no occurrence" => null!,
        "no data" => PushRig.Occurrence("evt_bad", cursor) with { Data = default },
        "disposed data" => PushRig.Occurrence("evt_bad", cursor) with { Data = Disposed() },
        _ => PushRig.Occurrence("evt_bad", cursor) with { Cursor = null! },
    };

    private static JsonElement Disposed()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement;
    }
}
