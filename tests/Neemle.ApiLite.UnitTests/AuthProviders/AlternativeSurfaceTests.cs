using Xunit;
using static Neemle.ApiLite.Tests.ProviderHarness;

namespace Neemle.ApiLite.Tests;

[Trait("Layer", "Unit")]
public sealed class AlternativeSurfaceTests
{
    private interface INeeded;

    private static ApiLiteAuthOptions Providers(bool rest, bool mcp)
    {
        var auth = new ApiLiteAuthOptions();
        if (rest) auth.Rest.Use(new StubProvider("r"));
        if (mcp) auth.Mcp.Use(new StubProvider("m"));
        return auth;
    }

    [Fact(DisplayName = "[SEC][UC-029] an MCP host requirement that names REST as its alternative is not satisfied by a REST provider")]
    public void An_mcp_requirement_naming_rest_is_refused()
    {
        var requirement = new ApiLiteRequirement(typeof(INeeded), "T.Auth") { OrProviderOn = AuthSurface.Rest };

        var missing = ApiLiteExtensions.Missing(new Registered(), [], [Host("asm", requirement)], Providers(rest: true, mcp: false));

        var line = Assert.Single(missing);
        Assert.Contains(typeof(INeeded).FullName!, line, StringComparison.Ordinal);
        Assert.Contains("needed by asm: T.Auth", line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-029] a requirement whose alternative is not an AuthSurface is refused even with providers on both surfaces")]
    public void An_undefined_alternative_is_refused()
    {
        var requirement = new ApiLiteRequirement(typeof(INeeded), "Things.Read") { OrProviderOn = (AuthSurface)99 };

        var missing = ApiLiteExtensions.Missing(new Registered(), [Module("asm", requirement)], [Host("asm", requirement)], Providers(rest: true, mcp: true));

        var line = Assert.Single(missing);
        Assert.Contains("needed by asm: Things.Read", line, StringComparison.Ordinal);
        Assert.DoesNotContain("IAuthenticationProvider", line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-029] an IAuthenticator requirement with a mismatched alternative does not fall back to its own surface")]
    public void A_mismatched_alternative_does_not_fall_back()
    {
        var onRest = new ApiLiteRequirement(typeof(IAuthenticator), "Things.Read") { OrProviderOn = AuthSurface.Mcp };
        var onMcp = new ApiLiteRequirement(typeof(IAuthenticator), "T.Auth") { OrProviderOn = AuthSurface.Rest };

        var missing = ApiLiteExtensions.Missing(new Registered(), [Module("asm", onRest)], [Host("asm", onMcp)], Providers(rest: true, mcp: true));

        var line = Assert.Single(missing);
        Assert.Contains("needed by asm: Things.Read; asm: T.Auth.", line, StringComparison.Ordinal);
        Assert.DoesNotContain("IAuthenticationProvider", line, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "[SEC][UC-029] a requirement whose alternative equals its own surface is satisfied by a provider there and refused without one")]
    public void An_alternative_equal_to_the_surface_counts()
    {
        var onRest = new ApiLiteRequirement(typeof(INeeded), "Things.Read") { OrProviderOn = AuthSurface.Rest };
        var onMcp = new ApiLiteRequirement(typeof(INeeded), "T.Auth") { OrProviderOn = AuthSurface.Mcp };
        var modules = new[] { Module("asm", onRest) };
        var hosts = new[] { Host("asm", onMcp) };

        var met = ApiLiteExtensions.Missing(new Registered(), modules, hosts, Providers(rest: true, mcp: true));
        var restOnly = ApiLiteExtensions.Missing(new Registered(), modules, hosts, Providers(rest: true, mcp: false));
        var neither = ApiLiteExtensions.Missing(new Registered(), modules, hosts, Providers(rest: false, mcp: false));

        Assert.Empty(met);
        Assert.Contains("options.Auth.Mcp.Use(provider)", Assert.Single(restOnly), StringComparison.Ordinal);
        Assert.Contains("options.Auth.Rest.Use(provider) or options.Auth.Mcp.Use(provider)", Assert.Single(neither), StringComparison.Ordinal);
    }
}
