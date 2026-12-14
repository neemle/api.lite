using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class DiscoveryServicesTests
{
    [Theory(DisplayName = "[UC-040] [APIL-93] AddApiLite registers the three modern methods in the method table")]
    [InlineData("server/discover")]
    [InlineData("tools/list")]
    [InlineData("tools/call")]
    public void The_modern_methods_are_registered(string method)
    {
        using var provider = new ServiceCollection().AddApiLite().BuildServiceProvider();

        Assert.True(provider.GetRequiredService<McpModernMethodTable>().TryGet(method, out _));
    }

    [Fact(DisplayName = "[UC-047] [APIL-93 AC5] a host that removed the change signal still has the default registry, "
                        + "and it takes tools")]
    public void The_default_registry_works_without_a_signal()
    {
        var services = new ServiceCollection().AddApiLite();
        services.RemoveAll<IMcpChangeSignal>();
        using var provider = services.BuildServiceProvider();

        McpWiringProbe.Isolated(() =>
        {
            var registry = provider.GetRequiredService<IMcpToolRegistry>();

            Assert.IsType<InMemoryMcpToolRegistry>(registry);
            Assert.Equal(1, registry.Add(McpRegistryFixtures.Tool("disco_runtime")));
            Assert.Null(provider.GetService<IMcpChangeSignal>());
        });
    }

    [Fact(DisplayName = "[UC-040] [APIL-93 AC5] with no host bound or registered and no registry, discover reports no "
                        + "tool capability and the list is empty")]
    public void With_no_host_nothing_is_offered()
    {
        var services = new ServiceCollection().AddLogging().AddApiLite();
        services.RemoveAll<IMcpToolRegistry>();
        using var provider = services.BuildServiceProvider();

        McpWiringProbe.Isolated(() =>
        {
            var discover = Answer(provider, McpServerDiscover.HandleAsync, "server/discover");
            var list = Answer(provider, McpModernToolsList.HandleAsync, "tools/list");

            Assert.Contains("\"capabilities\":{}", discover, StringComparison.Ordinal);
            Assert.Contains("\"tools\":[]", list, StringComparison.Ordinal);
        });
    }

    private static string Answer(IServiceProvider services, McpModernHandler handler, string method)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        using var response = new MemoryStream();
        context.Response.Body = response;
        using var request = JsonDocument.Parse($$"""{"jsonrpc":"2.0","id":1,"method":"{{method}}"}""");
        var call = new McpModernCall(context, method, "1", request.RootElement, new McpCaller(null));
        handler(call).GetAwaiter().GetResult().ExecuteAsync(context).GetAwaiter().GetResult();
        return Encoding.UTF8.GetString(response.ToArray());
    }
}
