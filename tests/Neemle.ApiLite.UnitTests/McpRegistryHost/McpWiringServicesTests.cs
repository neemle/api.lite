using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Collection("ApiLiteRegistry")]
[Trait("Layer", "Unit")]
public sealed class McpWiringServicesTests
{
    private sealed class Scoped;

    private static ServiceProvider Provider() =>
        new ServiceCollection().AddApiLite().BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

    [Fact(DisplayName = "[APIL-79] AddApiLite registers one in-memory tool registry and keeps a registry the host "
                        + "registered first")]
    public void AddApiLite_registers_the_default_registry()
    {
        var own = McpRegistryFixtures.Registry();
        using var plain = Provider();
        using var custom = new ServiceCollection().AddSingleton<IMcpToolRegistry>(own).AddApiLite()
            .BuildServiceProvider();

        var registry = plain.GetRequiredService<IMcpToolRegistry>();

        Assert.IsType<InMemoryMcpToolRegistry>(registry);
        Assert.Same(registry, plain.GetRequiredService<IMcpToolRegistry>());
        Assert.Same(own, custom.GetRequiredService<IMcpToolRegistry>());
        Assert.NotNull(plain.GetRequiredService<ApiLiteOptions>().Mcp);
    }

    [Fact(DisplayName = "[APIL-79] after the endpoint is mapped the default registry knows the host's generated tools")]
    public async Task The_mapped_hosts_catalogue_is_the_base()
    {
        await using var rig = await McpWiringRig.StartAsync();

        var refused = McpRegistryFixtures.Refusal(() => rig.Registry.Add(McpWiringProbe.Runtime("gen_alpha")));

        Assert.Contains("is a generated tool", refused.Message);
        Assert.Equal(1, rig.Registry.Remove("gen_mid"));
    }

    [Fact(DisplayName = "[APIL-79] before the endpoint is mapped the one registered host is the base; with none or "
                        + "with two no generated tool is known")]
    public void The_one_registered_host_is_the_base_before_mapping()
    {
        McpWiringProbe.Isolated(() =>
        {
            using var none = Provider();
            McpRegistryFixtures.Refusal(() => none.GetRequiredService<IMcpToolRegistry>().Remove("gen_mid"));

            ApiLiteRegistry.RegisterMcpHost(new McpWiringProbe().Registration);
            using var one = Provider();
            Assert.Equal(1, one.GetRequiredService<IMcpToolRegistry>().Remove("gen_mid"));

            ApiLiteRegistry.RegisterMcpHost(new("apil79.other", "Other", _ => null!));
            using var two = Provider();
            McpRegistryFixtures.Refusal(() => two.GetRequiredService<IMcpToolRegistry>().Remove("gen_mid"));
        });
    }

    [Fact(DisplayName = "[APIL-79] the host is created in a scope of its own when the registry reads its catalogue")]
    public void The_catalogue_is_read_in_a_scope()
    {
        var probe = new McpWiringProbe();
        var scoped = new ApiLiteMcpHostRegistration("apil79.scoped", "Scoped", services =>
        {
            services.GetRequiredService<Scoped>();
            return probe.Registration.Create(services);
        });
        using var provider = new ServiceCollection().AddScoped<Scoped>().AddApiLite()
            .BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        provider.GetRequiredService<McpBaseCatalogue>().Bind(scoped);

        Assert.Equal(1, provider.GetRequiredService<IMcpToolRegistry>().Remove("gen_mid"));
    }

    [Fact(DisplayName = "[APIL-79] MapApiLite binds its host and serves the registry over HTTP")]
    public async Task MapApiLite_serves_the_registry()
    {
        var probe = new McpWiringProbe();
        await using var host = await LoopbackMcpHost.StartAsync(
            services => services.AddApiLite(),
            routes => McpWiringProbe.Isolated(() =>
            {
                ApiLiteRegistry.RegisterMcpHost(probe.Registration);
                routes.MapApiLite();
            }));
        var registry = host.Services.GetRequiredService<IMcpToolRegistry>();
        registry.Remove("gen_mid");
        registry.Add(McpWiringProbe.Runtime("run"));
        using var client = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(10) };
        using var content = new StringContent(
            """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", System.Text.Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/mcp", content);

        using var listed = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            ["gen_alpha", "gen_zeta", "run"],
            listed.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(x => x.GetProperty("name").GetString()!));
    }
}
