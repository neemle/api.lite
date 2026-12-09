using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ResourceServerMarkerTests
{
    private static IReadOnlyList<string> Refusals(ApiLiteOptions options) => AuthStartup.Refusals(options.Auth, [], []);

    [Fact(DisplayName = "[UC-029] a provider registered without the marker reports IsResourceServer false on either surface")]
    public void Unmarked_is_false()
    {
        var options = new ApiLiteOptions();

        options.Auth.Rest.Use(new StubProvider("r"));
        options.Auth.Mcp.Use(new StubProvider("m"));

        Assert.False(options.Auth.Rest.Entries.Single().IsResourceServer);
        Assert.False(options.Auth.Mcp.Entries.Single().IsResourceServer);
    }

    [Fact(DisplayName = "[UC-029] AsResourceServer on a Mcp registration is recorded on that entry alone, in order, and the provider is the one given")]
    public void Mcp_marker_is_recorded()
    {
        var options = new ApiLiteOptions();
        var marked = new StubProvider("b");

        options.Auth.Mcp.Use(new StubProvider("a")).Use(marked, o => o.AsResourceServer()).Use(new StubProvider("c"));

        Assert.Equal([false, true, false], options.Auth.Mcp.Entries.Select(e => e.IsResourceServer));
        Assert.Equal(["a", "b", "c"], options.Auth.Mcp.Providers.Select(p => p.Name));
        Assert.Same(marked, options.Auth.Mcp.Entries[1].Provider);
        Assert.Empty(Refusals(options));
    }

    [Fact(DisplayName = "[UC-029] AsResourceServer returns the same options so it chains, and a configure that sets nothing leaves the entry false")]
    public void The_option_chains()
    {
        var options = new ApiLiteOptions();
        AuthProviderOptions? seen = null;

        options.Auth.Mcp.Use(new StubProvider("a"), o => seen = o.AsResourceServer());
        options.Auth.Mcp.Use(new StubProvider("b"), _ => { });

        Assert.NotNull(seen);
        Assert.Equal([true, false], options.Auth.Mcp.Entries.Select(e => e.IsResourceServer));
    }

    [Fact(DisplayName = "[UC-029] AsResourceServer on a Rest registration is refused at start-up naming the provider and the surface")]
    public void Rest_marker_is_refused()
    {
        var options = new ApiLiteOptions();

        options.Auth.Rest.Use(new StubProvider("web"), o => o.AsResourceServer());

        Assert.Equal(
            ["Auth.Rest has a provider named 'web' marked AsResourceServer(); only a provider on Auth.Mcp can be an MCP resource server."],
            Refusals(options));
    }

    [Fact(DisplayName = "[UC-029] AsResourceServer on Auth.Use(both) is refused at start-up naming the provider and the surface")]
    public void Both_marker_is_refused()
    {
        var options = new ApiLiteOptions();

        options.Auth.Use(new StubProvider("shared"), o => o.AsResourceServer());

        var lines = Refusals(options);

        Assert.Single(lines);
        Assert.Contains("Auth.Rest has a provider named 'shared' marked AsResourceServer()", lines[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[UC-029] the marker of one surface never appears on the other surface's entry of a same-named provider")]
    public void The_marker_stays_on_its_surface()
    {
        var options = new ApiLiteOptions();

        options.Auth.Mcp.Use(new StubProvider("same"), o => o.AsResourceServer());
        options.Auth.Rest.Use(new StubProvider("same"));

        Assert.True(options.Auth.Mcp.Entries.Single().IsResourceServer);
        Assert.False(options.Auth.Rest.Entries.Single().IsResourceServer);
        Assert.Empty(Refusals(options));
    }

    [Fact(DisplayName = "[UC-029] Auth.Use(both) without the marker leaves both entries false, and the configure runs once")]
    public void Both_without_the_marker_is_false_on_both()
    {
        var options = new ApiLiteOptions();
        var runs = 0;

        options.Auth.Use(new StubProvider("x"), _ => runs++);

        Assert.Equal(1, runs);
        Assert.False(options.Auth.Rest.Entries.Single().IsResourceServer);
        Assert.False(options.Auth.Mcp.Entries.Single().IsResourceServer);
        Assert.Empty(Refusals(options));
    }

    [Fact(DisplayName = "[UC-029] the marker refusal is one more line next to the name refusals, so MapApiLite shows all of them together")]
    public void The_marker_refusal_joins_the_others()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm"));
            var routes = Build(o =>
            {
                o.Auth.Rest.Use(new StubProvider("web"), m => m.AsResourceServer());
                o.Auth.Rest.Use(new StubProvider("bad name"));
            });

            var thrown = Assert.Throws<InvalidOperationException>(() => routes.MapApiLite());

            Assert.Contains("- Auth.Rest has a provider named 'bad name', which is not an OpenAPI component name", thrown.Message, StringComparison.Ordinal);
            Assert.Contains("- Auth.Rest has a provider named 'web' marked AsResourceServer()", thrown.Message, StringComparison.Ordinal);
            Assert.Empty(routes.DataSources);
        });
    }

    [Fact(DisplayName = "[UC-029] a Mcp marker does not stop MapApiLite")]
    public void A_mcp_marker_starts()
    {
        Isolated(() =>
        {
            ApiLiteRegistry.Register(Module("asm"));
            var routes = Build(o => o.Auth.Mcp.Use(new StubProvider("m"), m => m.AsResourceServer()));

            routes.MapApiLite();

            Assert.NotEmpty(routes.DataSources);
        });
    }

    [Fact(DisplayName = "[UC-029] the entry's IsResourceServer has no public setter and the options type has no public reader")]
    public void The_marker_is_read_only_on_the_entry()
    {
        var property = typeof(AuthProviderEntry).GetProperty(nameof(AuthProviderEntry.IsResourceServer))!;

        Assert.Null(property.SetMethod);
        Assert.DoesNotContain(typeof(AuthProviderOptions).GetProperties(), p => p.GetMethod?.IsPublic == true);
    }

    [Fact(DisplayName = "[UC-029] a null configure or a null provider is refused by both Use overloads, and a surface set to None() refuses the marked form too")]
    public void Arguments_are_checked()
    {
        var options = new ApiLiteOptions();

        Assert.Throws<ArgumentNullException>(() => options.Auth.Mcp.Use(new StubProvider("a"), null!));
        Assert.Throws<ArgumentNullException>(() => options.Auth.Use(new StubProvider("a"), null!));
        Assert.Throws<ArgumentNullException>(() => options.Auth.Mcp.Use(null!, o => o.AsResourceServer()));
        Assert.Throws<ArgumentNullException>(() => options.Auth.Use(null!, o => o.AsResourceServer()));
        Assert.Empty(options.Auth.Mcp.Entries);
        Assert.Empty(options.Auth.Rest.Entries);

        options.Auth.Mcp.None();

        Assert.Throws<InvalidOperationException>(() => options.Auth.Mcp.Use(new StubProvider("a"), o => o.AsResourceServer()));
        Assert.Throws<InvalidOperationException>(() => options.Auth.Use(new StubProvider("a"), o => o.AsResourceServer()));
        Assert.Empty(options.Auth.Rest.Entries);
    }
}
