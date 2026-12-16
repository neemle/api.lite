using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Neemle.ApiLite.Tests.VisibilityHost;

namespace Neemle.ApiLite.Tests;

[Collection("McpSecurity")]
[Trait("Layer", "Unit")]
public sealed class McpListBytesTests
{
    [Theory(DisplayName = "[UC-042][APIL-164 AC7] the same caller asking twice on an unchanged registry gets identical "
                          + "bytes on the legacy and the modern list, and a registry mutation changes them")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_bytes_are_stable_until_the_registry_changes(bool modern)
    {
        await using var rig = await RuntimeRig.StartAsync(
            Registration(Specs(Open), Rows((Open, Public))),
            services => services.AddSingleton<IAuthenticator, SecHeaderAuthenticator>()
                .AddSingleton<IAuthorizer, VisibilityCallers.Granting>());
        rig.Registry.Add(RuntimeEntries.With(RuntimeEntries.Signed, McpToolAccess.Authenticated));

        var first = await rig.ListAsync(modern, Plain);
        var second = await rig.ListAsync(modern, Plain);
        rig.Registry.Add(RuntimeEntries.With(RuntimeEntries.Open, McpToolAccess.Public));
        var changed = await rig.ListAsync(modern, Plain);

        Assert.Equal(first.Body, second.Body);
        Assert.NotEqual(first.Body, changed.Body);
        Assert.Contains(RuntimeEntries.Open, changed.Names());
    }

    [Fact(DisplayName = "[UC-042][APIL-164 AC8] a host with no protected tool, no registry entry and no hook lists its "
                        + "tools byte for byte as the plain renderer writes them")]
    public async Task A_host_without_protection_keeps_the_plain_bytes()
    {
        await using var provider = new ServiceCollection().BuildServiceProvider();
        var host = LegacyPinHost.Registration.Create(provider);
        await using var world = new RuntimeWorld();

        var wire = await world.ListAsync(host, Anonymous);

        var schemas = new Dictionary<string, string> { [LegacyPinHost.Alpha] = "{\"type\":\"object\"}" };
        Assert.Equal(McpWire.Envelope("1", McpToolsListJson.Render(host.BaseTools, schemas)), wire);
    }
}
