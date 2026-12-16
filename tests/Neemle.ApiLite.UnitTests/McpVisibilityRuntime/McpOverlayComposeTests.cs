using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class McpOverlayComposeTests
{
    [Fact(DisplayName = "[UC-042][APIL-164 f60babae] a request composes the catalogue once: the list filter and the "
                        + "list read the same composed list from the one registry snapshot")]
    public async Task One_view_composes_once()
    {
        var registry = new InMemoryMcpToolRegistry(() => []);
        registry.Add(RuntimeEntries.With(RuntimeEntries.Open, McpToolAccess.Public));
        await using var services = new ServiceCollection().AddSingleton<IMcpToolRegistry>(registry)
            .BuildServiceProvider();

        var view = McpOverlayView.Of(services, Specs(Open));

        Assert.Equal([RuntimeEntries.Open, Open], view.Tools.Select(tool => tool.Name).ToArray());
        Assert.Same(view.Tools, view.Tools);
    }
}
