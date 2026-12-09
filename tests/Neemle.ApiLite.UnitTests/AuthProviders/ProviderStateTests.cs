using Xunit;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class ProviderStateTests
{
    [Fact(DisplayName = "[UC-029] a surface nobody configured reports NeverConfigured")]
    public void Never_configured()
    {
        var options = new ApiLiteOptions();

        Assert.Equal(AuthSurfaceState.NeverConfigured, options.Auth.Rest.State);
        Assert.Equal(AuthSurfaceState.NeverConfigured, options.Auth.Mcp.State);
    }

    [Fact(DisplayName = "[UC-029] Use on one surface configures that surface alone")]
    public void Use_configures_one_surface()
    {
        var options = new ApiLiteOptions();

        options.Auth.Rest.Use(new StubProvider("a"));

        Assert.Equal(AuthSurfaceState.Configured, options.Auth.Rest.State);
        Assert.Equal(AuthSurfaceState.NeverConfigured, options.Auth.Mcp.State);
    }

    [Fact(DisplayName = "[UC-029] Auth.Use configures both surfaces")]
    public void Auth_use_configures_both()
    {
        var options = new ApiLiteOptions();

        options.Auth.Use(new StubProvider("a"));

        Assert.Equal(AuthSurfaceState.Configured, options.Auth.Rest.State);
        Assert.Equal(AuthSurfaceState.Configured, options.Auth.Mcp.State);
    }

    [Fact(DisplayName = "[UC-029] None() records that the surface was configured as having no provider")]
    public void None_is_its_own_state()
    {
        var options = new ApiLiteOptions();

        var returned = options.Auth.Mcp.None();

        Assert.Same(options.Auth.Mcp, returned);
        Assert.Equal(AuthSurfaceState.ExplicitlyNone, options.Auth.Mcp.State);
        Assert.Equal(AuthSurfaceState.NeverConfigured, options.Auth.Rest.State);
        Assert.Empty(options.Auth.Mcp.Providers);
    }

    [Fact(DisplayName = "[UC-029] None() twice stays None")]
    public void None_twice_is_none()
    {
        var options = new ApiLiteOptions();

        options.Auth.Rest.None().None();

        Assert.Equal(AuthSurfaceState.ExplicitlyNone, options.Auth.Rest.State);
    }

    [Fact(DisplayName = "[UC-029] a provider cannot be added to a surface set to None(), and None() cannot follow Use")]
    public void None_and_use_exclude_each_other()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.None();
        options.Auth.Mcp.Use(new StubProvider("m"));

        var useAfterNone = Assert.Throws<InvalidOperationException>(() => options.Auth.Rest.Use(new StubProvider("a")));
        var noneAfterUse = Assert.Throws<InvalidOperationException>(() => options.Auth.Mcp.None());

        Assert.Contains("Auth.Rest", useAfterNone.Message, StringComparison.Ordinal);
        Assert.Contains("Auth.Mcp", noneAfterUse.Message, StringComparison.Ordinal);
        Assert.Equal(AuthSurfaceState.ExplicitlyNone, options.Auth.Rest.State);
        Assert.Empty(options.Auth.Rest.Providers);
        Assert.Equal(AuthSurfaceState.Configured, options.Auth.Mcp.State);
    }

    [Fact(DisplayName = "[UC-029] Auth.Use after one surface was set to None() changes neither surface")]
    public void Auth_use_after_none_changes_nothing()
    {
        var options = new ApiLiteOptions();
        options.Auth.Mcp.None();

        Assert.Throws<InvalidOperationException>(() => options.Auth.Use(new StubProvider("a")));

        Assert.Empty(options.Auth.Rest.Providers);
        Assert.Equal(AuthSurfaceState.NeverConfigured, options.Auth.Rest.State);
        Assert.Equal(AuthSurfaceState.ExplicitlyNone, options.Auth.Mcp.State);
    }

    [Fact(DisplayName = "[UC-029] Auth.Use after REST was set to None() is refused the same way")]
    public void Auth_use_after_rest_none_changes_nothing()
    {
        var options = new ApiLiteOptions();
        options.Auth.Rest.None();

        Assert.Throws<InvalidOperationException>(() => options.Auth.Use(new StubProvider("a")));

        Assert.Empty(options.Auth.Mcp.Providers);
    }

    [Fact(DisplayName = "[UC-029] there is no cleared state and no Clear member on the options types")]
    public void There_is_no_clear()
    {
        var states = Enum.GetNames<AuthSurfaceState>();
        var members = new[] { typeof(AuthSurfaceProviders), typeof(ApiLiteAuthOptions), typeof(AuthSurface) }
            .SelectMany(t => t.GetMembers())
            .Select(m => m.Name)
            .Concat(states);

        Assert.Equal(["NeverConfigured", "Configured", "ExplicitlyNone"], states);
        Assert.DoesNotContain(members, name => name.Contains("Clear", StringComparison.OrdinalIgnoreCase));
    }
}
