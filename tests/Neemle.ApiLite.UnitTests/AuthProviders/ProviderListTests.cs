using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProviderListTests
{
    private static string[] Names(AuthSurfaceProviders surface) => [.. surface.Providers.Select(p => p.Name)];

    [Fact(DisplayName = "[UC-029] two providers added to REST are reported in the order they were added")]
    public void Rest_keeps_the_order_of_use()
    {
        var options = new ApiLiteOptions();

        options.Auth.Rest.Use(new StubProvider("a")).Use(new StubProvider("b"));

        Assert.Equal(["a", "b"], Names(options.Auth.Rest));
        Assert.Empty(options.Auth.Mcp.Providers);
    }

    [Fact(DisplayName = "[UC-029] Auth.Use registers the provider on both surfaces, in order, and chains")]
    public void Use_registers_on_both_surfaces()
    {
        var options = new ApiLiteOptions();
        var first = new StubProvider("a");

        options.Auth.Use(first).Use(new StubProvider("b"));

        Assert.Equal(["a", "b"], Names(options.Auth.Rest));
        Assert.Equal(["a", "b"], Names(options.Auth.Mcp));
        Assert.Same(first, options.Auth.Rest.Providers[0]);
        Assert.Same(first, options.Auth.Mcp.Providers[0]);
    }

    [Fact(DisplayName = "[UC-029] REST and MCP given different lists keep different registries")]
    public void Surfaces_keep_different_lists()
    {
        var options = new ApiLiteOptions();

        options.Auth.Rest.Use(new StubProvider("r1"));
        options.Auth.Mcp.Use(new StubProvider("m1")).Use(new StubProvider("m2")).Use(new StubProvider("m3"));

        Assert.Equal(["r1"], Names(options.Auth.Rest));
        Assert.Equal(["m1", "m2", "m3"], Names(options.Auth.Mcp));
    }

    [Fact(DisplayName = "[UC-029] the list a caller reads is a copy: a later Use does not change it")]
    public void The_list_is_a_copy()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.Use(new StubProvider("a"));
        var read = options.Auth.Rest.Providers;

        options.Auth.Rest.Use(new StubProvider("b"));

        Assert.Equal(["a"], read.Select(p => p.Name));
        Assert.Equal(2, options.Auth.Rest.Providers.Count);
    }

    [Fact(DisplayName = "[UC-029] a null provider is refused by Use on a surface and on both")]
    public void A_null_provider_is_refused()
    {
        var options = new ApiLiteOptions();

        Assert.Throws<ArgumentNullException>(() => options.Auth.Rest.Use(null!));
        Assert.Throws<ArgumentNullException>(() => options.Auth.Use(null!));
    }

    [Fact(DisplayName = "[UC-029] the options AddApiLite registers carry the providers the callback added")]
    public void AddApiLite_keeps_the_providers()
    {
        var services = new ServiceCollection().AddApiLite(o => o.Auth.Mcp.Use(new StubProvider("m")));

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<ApiLiteOptions>();

        Assert.Equal(["m"], Names(options.Auth.Mcp));
        Assert.Empty(options.Auth.Rest.Providers);
    }
}
