using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Integration")]
public sealed class ProposedOrderEditProbeTests
{
    [Fact(DisplayName = "[SEC][UC-009] a constraint is judged before the permission, so a bad value is refused whether "
                        + "or not the caller holds it")]
    public async Task The_constraint_comes_first()
    {
        var denied = new EndpointRuntimeHarness.RecordingAuthorizer(false);

        var refused = await Dispatch("t.permitted", """{"mode":"z"}""", denied);
        var granted = await Dispatch("t.permitted", """{"mode":"z"}""", new EndpointRuntimeHarness.StubAuthorizer(true));

        Assert.Empty(denied.Calls);
        Assert.True(refused.GetProperty("isError").GetBoolean());
        Assert.Contains("mode must be one of: a", refused.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("mode must be one of: a", granted.GetRawText(), StringComparison.Ordinal);
    }

    private static async Task<JsonElement> Dispatch(string tool, string arguments, IAuthorizer authorizer)
    {
        var collection = EndpointRuntimeHarness.BaseServices(null);
        collection.AddSingleton(authorizer);
        await using var services = collection.BuildServiceProvider();
        var host = Activator.CreateInstance(AsTypedFixture.Built.Value.GetType("Typed.TypedMcp")!)!;
        var dispatch = host.GetType().GetMethod("GeneratedTool", BindingFlags.NonPublic | BindingFlags.Instance)!;
        using var parsed = JsonDocument.Parse(arguments);
        var answer = await (Task<string>)dispatch.Invoke(
            host,
            [
                tool, services, new McpCaller(AsTypedFixture.Caller.ToString()), "1", AsTypedFixture.Caller,
                parsed.RootElement,
            ])!;
        using var document = JsonDocument.Parse(answer);
        return document.RootElement.GetProperty("result").Clone();
    }
}
