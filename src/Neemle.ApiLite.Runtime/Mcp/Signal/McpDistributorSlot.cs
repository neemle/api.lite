using Microsoft.Extensions.DependencyInjection;

namespace Neemle.ApiLite;

internal sealed class McpDistributorSlot(IServiceProvider services)
{
    private IMcpSignalDistributor? held;

    private object? gate;

    internal IMcpSignalDistributor Value => LazyInitializer.EnsureInitialized(
        ref held, ref gate, () => services.GetRequiredService<IMcpSignalDistributor>());
}
