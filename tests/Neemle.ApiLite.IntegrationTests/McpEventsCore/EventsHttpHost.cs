namespace Neemle.ApiLite.Tests;

internal sealed class EventsHttpHost : McpHost
{
    protected override IReadOnlyList<McpToolSpec> Catalogue { get; } = [new("base_one", "generated one", [])];
}
