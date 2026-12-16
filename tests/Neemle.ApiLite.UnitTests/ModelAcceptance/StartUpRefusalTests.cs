using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class StartUpRefusalTests
{
    private static Exception? Start(GateBuild build, bool mcp, bool registered)
    {
        var module = mcp ? null : Assert.Single(
            ApiLiteRegistry.Modules, m => m.Assembly == build.Assembly.GetName().Name);
        Exception? thrown = null;
        RegistryIsolation.Run(() =>
        {
            if (mcp) ApiLiteRegistry.RegisterMcpHost(build.Registration!);
            else ApiLiteRegistry.Register(module!);
            using var provider = HostServices.Of(build, registered).AddLogging().BuildServiceProvider();
            thrown = Record.Exception(() => new StartUpRoutes(provider).MapApiLite());
        });
        return thrown;
    }

    [Theory(DisplayName = "[APIL-185 AC6] MapApiLite itself refuses to start a host whose declared model service is "
        + "not registered, naming the service and the route or tool that needs it")]
    [InlineData("lv", false)]
    [InlineData("lv", true)]
    [InlineData("org", false)]
    [InlineData("org", true)]
    public void Start_up_refuses_a_missing_service(string host, bool mcp)
    {
        var shape = HostShape.Named(host);
        var build = mcp ? GateBuilds.Mcp(shape) : GateBuilds.Rest(shape);

        var refusal = Assert.IsType<InvalidOperationException>(Start(build, mcp, registered: false));

        Assert.Contains("the generated API needs services that are not registered", refusal.Message);
        Assert.Contains("- " + shape.Access + ", needed by ", refusal.Message);
        Assert.Contains(mcp ? "MCP tool root" : "RestController.Root", refusal.Message);
    }

    [Theory(DisplayName = "[APIL-185 AC6] MapApiLite starts the same host once the declared model service is "
        + "registered")]
    [InlineData("lv", false)]
    [InlineData("lv", true)]
    [InlineData("org", false)]
    [InlineData("org", true)]
    public void Start_up_accepts_a_registered_service(string host, bool mcp)
    {
        var shape = HostShape.Named(host);
        var build = mcp ? GateBuilds.Mcp(shape) : GateBuilds.Rest(shape);

        Assert.Null(Start(build, mcp, registered: true));
    }
}
